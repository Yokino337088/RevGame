# RevGame GitHub Actions 与远征回归

**自动化断言和回归由 GitHub Actions 默认运行。** 下面的本地命令用于用户本轮明确委托的测试，次数未指定时跑一轮。新增可重复用例时，推荐沿用项目测试入口接入流水线。 [项目最高交付规范](../../../../AGENTS.md#最高交付规范)

从任务改动的文件和当前目标提交出发。查对应 YAML 的 `on`、`paths`、`if`、`needs` 和 `uses`，再读实际失败的 job、step、退出码与日志。验收记录使用完整 SHA。先看失败发生在依赖、编译、配置加载、规则断言、Unity 导入还是验包，后续被跳过的步骤单独核对。

## 原生资源与代码联合发布 V2

Android、PC 的 Full/Lite 共用已提交的原始 AB。普通游戏包仍由用户手动选择游戏构建工作流，Both 才会产出同平台两种包。不要用预热或规则检查冒充 Player。代码或资源输入经 main 规范路由触发资源发布，双签通过才可切换 V2 入口。核对 tools/UnityCI/resource_catalog.py、resource_groups.py、revpatch.py 与 gameci_release.py 的同版状态。

新客户端手动查 game-assets/{PC|Android}/updates/v2/{preview|release}/latest.json，资源单独签名在 updates/v2/resources.json。V1 入口继续保留。核对平台、渠道、宿主、规则约定与源 AB，检查 URL 固定的下载许可、原始文件与发布先后关系。Cloudflare 限流和月度预算同时覆盖核心与可选资源。普通内容更新不需要重新部署 Worker，修改验证逻辑才同步网关。首次业务读取前只能使用本机签名目录，不能因 GitHub 不可达而阻止离线进入。

## 改远征规则或排查离线回归

日常运行 RevPolicy，资源归属由实际改动触发。主分支规范通过后，按整次推送的文件差异分别发送 `revgame-input-assets`、`revgame-input-native` 和 `revgame-input-warm`，只启动需要的下游工作流。普通业务 C# 仍编译，单改运行时脚本或平台 AB 成品时跳过三端预热。源资源、编辑器、插件或导入环境同时变化时保留预热。`tools/UnityCI/policy_scope.py` 按各测试工程引用的源码和输入选择任务。Ubuntu 的 `offline-rules` 分别选择远征或围棋规则，Windows 的 `duel-prediction` 和 `pvp-service` 独立运行。手动运行[规范检查](../../../../.github/workflows/revgame-policy.yml)覆盖全部规则、弱网模拟及配套工具。真实 KCP 和三通道弱网对照分别在各自工作流手动启动。

用户委托本地规则回归时，在仓库根按范围运行与 CI 同构的对应步骤。测试读取已导出的 `Assets/GameRes/Data`，显示实际完成的场景和断言，失败返回非零。只查 Boss 可将导表目录作为第一个参数，随后传入 `boss`。默认运行不给参数。

```powershell
dotnet build RevGame_Client/Tests/CombatAttackRegression/CombatAttackRegression.csproj -c Release
dotnet run --project RevGame_Client/Tests/CombatAttackRegression/CombatAttackRegression.csproj -c Release --no-build
dotnet run --project tools/PvpRulesChecks/PvpRulesChecks.csproj -c Release
python tools/RevPolicy/check.py --staged
```

按故障阶段定位。

| 现场 | 核对入口和修法 |
| --- | --- |
| `CS0246`、缺成员或工程引用 | 从 `CombatAttackRegression.csproj` 检查链接的真实代码。离线宿主用 `OfflineHost.cs` 适配没有 Unity 的依赖。框架门面改签名时同时核对这些适配者，纯 C# 定义直接链接框架源码，保持失败以非零退出。 |
| 数值表或初始棋局报错 | 核对同一提交的 `GameRes/Data`、类型化装配、真实阵营占格、技能触发前置，先确认夹具能建立有效场景。调数据走正式源表和导表。 |
| 规则断言失败 | 先看固定输入和失败信息里的章号、招式、序号、模拟时间、期望与实测。沿真实业务入口复现。用策划配置推导可调值，用业务契约验证阶段与结果。 |
| Unity 里正常但离线编译失败 | 比较 Unity 的实际程序集和测试项目的显式 `Compile` 列表、编译符号及宿主。`047381a0` 考虑的是统一日志新增依赖，保留真实状态机与错误行为。 |
| 导入、原生、AB 或 Player 失败 | 查实际 Unity 版本、目标平台和此 SHA 的依赖与资源。继续走对应的导入、回写或出包入口。 |

远征断言在 `RevGame_Client/Tests/CombatAttackRegression` 和业务的 `Services/Battle/Diagnostics`。对技能调序，读本章导表的归属与正式轮转，再用真实预警事件验证顺序。对冷却，从实际收招计时，按配置核对后续出招。等待上界由蓄力、分段、收招、公共间隔和固定步长推导。血线测试按实际主将血量造局，核对狂暴的触发与次数。缓存改动使用同一输入分别调用缓存与未缓存入口，逐项比较结果与顺序。可调手感与固定业务约束须在相应代码旁标明，禁止把丢失命中、提前施法或泄漏状态改成通过。

事件监听先收集这一模拟步的回执，随后在测试入口断言。`RevEvent` 会隔离监听异常，把断言留在外层，可以直接报出提前出招的章号、技能和两个时间，省去从后续的轮次超时反推第一处错误。

命中远征输入时，默认配置全量由 `offline-rules` 执行。维护数值调参相关断言时，可将合法的时间、倍率或行序变体和能识别规则破坏的反例加入可重复的用例。固定种子和步长，回收事件订阅与状态机。需要报告云端结果时，按提交 SHA 读取实际运行。用户委托的单项本地诊断按指定范围执行。 [远征控制台回归](../../../../RevGame_Client/Tests/CombatAttackRegression/README.md) · [统一日志依赖的修复实例](https://github.com/Yokino337088/RevGame/commit/047381a0bcbbd1718f70df1c51d5630aa45a92e2)

## Android 完整离线包

按 [离线压缩专题](offline-android.md) 定位 `--offline`。Android 测试包、正式包及总出包自动压缩。压缩只用于实际 Android 出包；云端三端补包和导入预热不参与。核对源文件与交付摘要、回退警告、签名 APK 大小和版本，回归用例在 `tools/UnityCI/test_release_offline.py`。

## 选择流水线

下列文件位于 `.github/workflows`。涉及资源、出包或发布时先定位源码提交和允许的任务。游戏安装包的手动入口由用户启动，明确委托时按本轮权限执行。推送触发的常规检查、原生校验和 AB 回写按仓库现行配置运行。

| 要交付的内容 | 实际入口与验收 |
| --- | --- |
| 主分支或 PR 的代码和资产 | `revgame-policy.yml` 核对规范，并按改动选择离线规则、决斗预测及围棋服务。同一流程在编译输入变化时执行 GameCI 导入和 Unity 脚本编译。游戏测试仍走其对应入口。 [规范任务](../../../../.github/workflows/revgame-policy.yml) |
| 决斗原生接口、协议或库 | `revgame-native-windows.yml` 构建 Windows DLL、Android 双 ABI 和 WebGL 归档。Windows、Linux 与 wasm32 回放一致后一起回写四份客户端库及回执，通知常规检查。 [原生工作流](../../../../.github/workflows/revgame-native-windows.yml) |
| 源资源、图集或需要重建的 AB | 默认只验本机目标包，通过后与源码一起推送。`revgame-asset-bundles.yml` 验证已入库的包，只补建缺版目标，自动合验后回写。排查云端产物时核对 `RevGame-AB-Source`、公共映射及清单。 [三端 AB 工作流](../../../../.github/workflows/revgame-asset-bundles.yml) |
| Revolution 运行库升级和跨 Unity 版本兼容 | `revgame-revolution-compatibility.yml` 从实际导入来源读取包和提交，调用固定版本的 Revolution 可复用兼容性工作流。检查版本矩阵的导入与编译结论。 [兼容性检查](../../../../.github/workflows/revgame-revolution-compatibility.yml) |
| Android、Windows 或 WebGL 的 GameCI 测试包 | `revgame-gameci-test-android.yml`、`revgame-gameci-test-windows.yml`、`revgame-gameci-test-webgl.yml` 手动调用统一打包流程。看测试包身份、测试能力和实际产物。 [Android](../../../../.github/workflows/revgame-gameci-test-android.yml) · [Windows](../../../../.github/workflows/revgame-gameci-test-windows.yml) · [WebGL](../../../../.github/workflows/revgame-gameci-test-webgl.yml) |
| 单平台 GameCI 正式包 | `revgame-gameci-personal-android.yml`、`revgame-gameci-personal-windows.yml`、`revgame-gameci-personal-webgl.yml` 手动触发，先调用 `revgame-release-checks.yml`，再调用 `revgame-gameci-personal-release.yml`。通用任务按目标平台预检、打包、验包，上传绑定 SHA 的产物。WebGL 还接云端首屏检查和 Pages。 [正式前置检查](../../../../.github/workflows/revgame-release-checks.yml) · [通用 GameCI 任务](../../../../.github/workflows/revgame-gameci-personal-release.yml) · [WebGL 发布](../../../../.github/workflows/revgame-gameci-personal-webgl.yml) |
| 独立的 IL2CPP 正式出包入口 | `revgame-il2cpp-release.yml` 明确选择 Windows 或 Android 后先验已提交的目标平台 AB，再走该入口的出包、验包和产物交付。按本轮用户指定的入口选择。 [IL2CPP 手动入口](../../../../.github/workflows/revgame-il2cpp-release.yml) |
| 全平台总发布 | `revgame-bundle-release.yml` 手动触发，整合同 SHA 的正式包、测试包、双端服务端和 WebGL 首屏结果，再组装并上传 Releases。查看汇集步骤和实际附件，而不是只读 GameCI 的构建日志。 [全平台总发布](../../../../.github/workflows/revgame-bundle-release.yml) |
| WebGL 网页启动证据 | `revgame-webgl-browser-smoke.yml` 下载本次产物，按 Pages 布局准备预览，启动真实浏览器查首屏并保留证据，同一构建的浏览器检查成功后再走后续发布任务。 [WebGL 首屏检查](../../../../.github/workflows/revgame-webgl-browser-smoke.yml) |
| 服务端产物 | `revgame-server-publish.yml` 接服务端或共享规则、原生库的主分支改动，也接受手动运行。`revgame-server-package.yml` 组装双平台服务端并跑验收。标签 `server-v*` 的推送在构建通过后归档到 Release，业务改动回原有联机验收入口。 [服务端入口](../../../../.github/workflows/revgame-server-publish.yml) · [可复用双平台构建](../../../../.github/workflows/revgame-server-package.yml) |

## 核对回写、缓存和发布边界

- 原生与 AB 回写的普通检查用 `revgame-native-synced` 或 `revgame-ab-synced` 通知。消费者核对 `client_payload.sha` 是否等于本轮 SHA。发布门禁复用该提交已有的规范和 Unity 编译结果。看到旧源码的成功结果时，继续跟到实际回写提交的检查。 [同 SHA 校验实现](../../../../tools/UnityCI/release_checks.py)
- 资源改动在本机目标验收通过并推送成功后完成交付。云端补包和回写由工作流后台接续。用户明确委托核对回写时，检查平台清单、哈希、映射与配套文件。GameCI 从所选提交读取该平台 AB。 [GameCI 与回写细节](gameci-build-delivery.md)
- 导入缓存属于加速。交付证据来自真实的编译、构建和验包回执。定位压缩、资源加载、浏览器首屏或 DLL 时保留目标平台与同一 SHA，选择实际依赖的步骤重验。
- 修改工作流同时检查权限和失败传播。共享构建参数从调用工作流传入，PR 使用目标基线的 RevPolicy，正式发布只读取同 SHA 的检查。改步骤名称或 job ID 前，先查发布门禁及消费脚本。可验证的失败保留给工作流结果。 [发布门禁实现](../../../../tools/UnityCI/release_checks.py)
