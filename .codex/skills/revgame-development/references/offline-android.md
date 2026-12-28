# RevGame Android 全资源离线压缩与 APK 包体优化

检索词：首包体积、无损压缩、安卓安装包瘦身、离线资源、首次启动解压、`--offline`、`revab-lzma-1`、LZMA、LZ4、CRC、缓存重建、`资源/离线首包状态`。

## 资源覆盖与首启解压

**PC 和 Android 的版本检查只由玩家手动发起。** 初始化不连 GitHub、不自动查版本、不强制更新。先加载本机可用版，进入可操作大厅才确认普通试运行。设置中的检查、看明细和确认下载分开，普通更新重启生效。Lite 可选玩法仍在需要时单独准备，不能借玩法下载悄悄切换版本。 Android 首次启动只用 GameStartupGuard 显示本地准备进度，保持原包与 LZ4 缓存分离。正式 Loading 及其传递依赖必须等 RevPatchPlayer.PrepareLocalAsync 完成、资源策略从当前快照建立后才读。V2 覆盖以原始入库 AB 内容为准，不得把 APK 内转码数据当成更新源。

## 先确认要解决什么

- 玩家安装后不额外下载玩法资源，走本文及 [Revolution 离线技能](../../revolution-offline-bundle/SKILL.md)。保留所有玩法素材，图片、音频、动画、Shader 和导入质量不变。联网对局仍有网络要求。
- 如果只要评估，优先拆同一提交的正式包和清单，列出预算及取舍。不要直接改压缩参数、降采样、移除内容或改为 CDN 下载。
- 改源资源、图集或 AB 归属，先按 [原工程 AB 流程](gameci-build-delivery.md#gameres-推送后自动补齐三端-ab) 做同版发布。仅改封装、说明或插件不需要重打原包。普通远征离线规则回归见 [GitHub Actions](github-actions.md)。
- 用户手动出包。仅本轮明确委托时才代为触发、本机出包、跑本地断言或真机回归，按授权范围分别执行。默认压缩不增加任何执行授权。

## 从现象定位源码

以下仓库路径从 RevGame 根起算。Unity 工程为 `RevGame_Client/UnityProject/RevGame.Unity`。

| 用户问法或错误 | 第一处检查 | 接下来追到 |
| --- | --- | --- |
| 找不到选项、为何这次没压缩 | [测试包](../../../../.github/workflows/revgame-gameci-test-android.yml)、[正式包](../../../../.github/workflows/revgame-gameci-personal-android.yml)、[总出包](../../../../.github/workflows/revgame-bundle-release.yml) | [共享工作流](../../../../.github/workflows/revgame-gameci-personal-release.yml) 的 `--offline` 和 `-offline-v1`，只有 Android 且非 import_only 才自动启用。导入和 Editor DLL 共用预热键，工程与机器 Bee 按包型隔离 |
| 普通包与离线包如何切换、出现回退告警 | [gameci_release.py](../../../../tools/UnityCI/gameci_release.py) 的 prepare / verify / restore | [offline_delivery.py](../../../../tools/UnityCI/offline_delivery.py) 的 stage / verify / restore，查看是否返回有效 delivery 和是否记录 sourceFiles |
| 资源目录大小变化、CRC 不一致 | [RevCLI 封装器](../../../../RevGame_Client/UnityProject/Revolution.RevCLI/revautomation/offline_bundle.py) 的 keep_dependencies、prepare、verify | [Unity 编辑器复核](../../../../RevGame_Client/UnityProject/RevGame.Unity/Assets/Revolution/Editor/RevResourceSystem/ABTool/Pipeline/RevOfflineBundleAudit.cs) |
| 进度卡住、启动缓存没复用 | [GameFlow.Scenes.cs](../../../../RevGame_Client/UnityProject/RevGame.Unity/Assets/GameScripts/Flow/States/GameFlow.Scenes.cs) 的 SwitchSceneAsync / ReportOfflineProgress | [RevOfflineBundles.cs](../../../../RevGame_Client/UnityProject/RevGame.Unity/Assets/Revolution/Runtime/RevResourceSystem/Facade/RevOfflineBundles.cs) 的 PrepareAndroidAsync / InspectCache / InstallAsync / Status |
| 签名 APK 与资源清单不符 | [release.py](../../../../tools/UnityCI/release.py) 的 bundle_inventory / check_packaged_paths / check_android | [出包回归用例](../../../../tools/UnityCI/test_release_offline.py) 覆盖默认模式、离线副本、损坏、原件回退及目录切换中断 |

从仓库根检索。代码搜索库默认查业务脚本，框架快照、CLI 和工作流用 `rg` 补查。

```powershell
./tools/RevGameSearch.ps1 -Query ReportOfflineProgress -Scope GameScripts/Flow
rg -n -- 'offline_delivery|sourceFiles|--offline' .github/workflows tools/UnityCI
rg -n 'revab\.offline-|资源/离线首包状态|RevOfflineBundles|revab-lzma-1' RevGame_Client/UnityProject/RevGame.Unity/Assets/Revolution RevGame_Client/UnityProject/Revolution.RevCLI/revautomation
```

## 制作与交付边界

1. 以同版 Android 原件的 `BuildManifest.json` 和 `revGameResourceInput` 为依据，先查平台、主包、业务 AB、依赖清单、映射和 SHA-256。RevGame 使用内置 RevAB。通用封装器及加载器回 Revolution 源仓库改，再同步 RevCLI 和框架包锚点。只读插件缓存，不在那里修源码。
2. 按 [项目命令](gameci-build-delivery.md#android-全资源离线压缩自动) 在新目录 `Library/RevOfflinePreview/Android` 制作候选，保留 `--keep ui_loading` 和递归依赖。本版包括 atlas_uiloading、font_cjk、material_background、shared_shaders。改启动页要重查依赖，动态引用需显式保留。编辑态以项目 RevCLI `--mode live` 运行 `revab.offline-preview` 并查 `revab.offline-status`。校验结束后只清理本轮创建的候选。
3. Actions 的隔离检出先验原件，再创建候选，保留原始及交付两份摘要。候选准备可回退时先复验原件并明确标记普通包。源包损坏、构建期间被替换、APK 文件缺失、混平台、签名或身份异常必须阻止交付。无论构建结果如何都检查恢复步骤。不要直接运行受 Actions 检出限制的准备脚本修改本地工程。
4. 普通 APK、三端自动补包、导入预热、Windows、WebGL 沿用原链路。两种 Android 包的导入缓存隔离。别将交付副本、手机缓存、临时签名文件或本地 APK 写回版本库。

## 设备复核与报告

加载遮罩先显示，缓存处理位于首次读表前，进度按包数投射到 2% 至 15% 段。进入战斗后不临时转码。受托测真机时绑定同版 Android 开发包，先 `rev_discover`，再通过项目 RevMCP 或 GM 面板调用无参 `资源/离线首包状态`。目录 `persistentDataPath/RevOffline/lz4-v1` 仅存缓存，严禁清除玩家存档。

| 观察 | 通过条件或下一步 |
| --- | --- |
| 首次断网启动 | 能看加载页、进入大厅和已解锁玩法，核对音乐、无尽换景和回忆录；ready、active=total、created+reused=total |
| 同版重启 | 缓存完整时 reused=total，区分验摘要时间与首次转码时间 |
| 更新、中断、损坏 | 核对相同内容复用、缺项重建、取消不接管半套路径，记录真实状态 |
| builtin / fallback | 查开关、清单标记、磁盘空间、摘要、CRC 与解析器占用。回退可读原生包，不计为缓存命中 |

## 体积分账与历史证据

以十进制 MB 报告，分别列出业务 AB、含主包清单的目录（排除 .meta）、实际签名 APK、手机缓存及额外磁盘开销。比较相同源码、资源指纹、架构与包型，写明提交、Build ID、选项、是否回退、实际下载产物以及冷启和二启时间。`100,000,000` 字节是现有工作流的 APK 告警线，80 MB 是争取目标。没有生成 APK 时只报告资源结果和待验证项。

[4fa45545 历史样例](https://github.com/Yokino337088/RevGame/commit/4fa45545da78eb75ab521c28104fbb4d8fcade2d) 中 125 个业务包全部保留，66 个转换并通过 Unity 双重 CRC，59 个沿用原格式。含清单目录从 122,594,398 到 92,474,099 字节，净省 30,120,299 字节。这个结果不能证明 APK 已小于 100 MB，也不能作为新版固定验收数量。详见 [项目 Wiki](https://github.com/Yokino337088/RevGame/wiki/安卓包体优化-完整资源怎样无损压缩) 和 [框架 Wiki](https://github.com/Yokino337088/Revolution/wiki/Android离线资源压缩与首次启动缓存)。
