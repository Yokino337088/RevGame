# RevGame IL2CPP 正式包

出包按用户当次要求从 GitHub Actions 手动运行。普通提交继续触发 RevGame 规范检查。成功后从对应运行的 **Artifacts** 领取完整的 Windows x64 游戏目录或 Android APK。安卓正式包和测试包的 android_arch 可选 64bit（默认）、32bit 或 Both（分开生成），与 Full / Lite 独立。一键发布固定包含两种位数，按手机系统位数选择对应 APK。项目在出包前提交与所选代码版本配套的 AB（游戏资源包）。 [RevGame 规范检查](https://github.com/Yokino337088/RevGame/actions/workflows/revgame-policy.yml)

拥有仓库写权限的成员可在 **Actions → 对应的出包工作流 → Run workflow** 选择 `main` 手动运行。执行时沿用仓库已配置的 Unity 授权和目标平台签名。 [GitHub 手动运行权限](https://docs.github.com/en/actions/how-tos/manage-workflow-runs/manually-run-a-workflow)

中国版 Unity 授权使用 **RevGame IL2CPP 正式出包**。点 **Run workflow**，选 `main` 和单一目标 `windows` 或 `android`。每个目标使用自己的托管 Windows runner、独立检出和按平台区分的并发组。 [中国版工作流](https://github.com/Yokino337088/RevGame/actions/workflows/revgame-il2cpp-release.yml)

## RevPatch 逻辑增量发布

Windows 和 Android 的首个兼容安装包仍需由维护者手动构建。此后修改 `Assets/GameScripts/Core/Patches` 中已登记方法的实现，正常推送到 `main` 就会触发规则编译、调用桥比对及联合清单签发。同版资源齐全时沿用已有 AB。改了宿主代码、函数签名或不兼容的核心资源，旧客户端会要求安装新版。WebGL 沿用 Pages。

在仓库根目录用 Python 3.11 以上及 .NET 8 SDK 生成本机候选。命令要求新的输出目录，只生成补丁、调用桥副本及索引，不签发、不构建 Player。

```powershell
$out = Join-Path $env:TEMP ("RevPatch-" + [guid]::NewGuid().ToString("N"))
py -3.13 -B tools/UnityCI/revpatch.py build --out "$out"
```

- [规范检查](../../.github/workflows/revgame-policy.yml) 比对候选桥和入库的 `GameRulesPatch.g.cs`。修改方法签名时用同版 [Revolution.PatchCompiler](../Revolution.PatchCompiler) 生成新桥并修正调用方。
- [联合发布](../../.github/workflows/revgame-asset-bundles.yml) 使用已有 `game-assets` 写入入口。`REVGAME_ASSET_SIGNATURE_KEY` 只签资源、地址承诺和下载许可，`REVGAME_PATCH_SIGNATURE_KEY` 只签代码和配套资源的联合目录。两者都是受信任发布步骤的独立 RSA PEM 私钥，与 `asset_public_key.txt`、`patch_public_key.txt` 中的 Base64 公钥模数配对。禁止把私钥放进源码、构建产物或客户端。缺少任意一把时整批停止，保留原有发布目录。
- 首次使用 V2 要安装配套基础客户端。设备按平台检查 `{PC,Android}/updates/v2/{preview,release}/latest.json`。测试包还带 `patch_lan_public_key.txt` 对应的独立预览公钥。本机代码预览沿用原局域网路径 `/{平台}/updates/preview/latest.json`，只能供同宿主、同资源版的测试包使用。预览私钥只留在本机，支持经 `revpatch.py lan --key-file -` 的标准输入传入，不给正式包或云端签名步骤。
- 两条原生出包入口在独立检出中执行 `build --player`，注入 `RevPatchBase.json` 和 `GameRulesAot.g.cs`，复核并清理临时文件。总发布在 `release-manifest.json` 的 `revPatch` 字段记录源码、宿主、逻辑、资源和 AOT 摘要。缺回执时查同一提交的规范检查和 Unity 脚本编译状态，发版不依赖额外的检查服务。

## V2 同版资源与代码

外层 RevPatch 联合信封仍用 schema 1，内层的 `resources` 是一份已经独立签名的原始资源信封，平台独立入口为 `updates/v2/resources.json`。资源载荷 schema 2 保存完整的 `files` 和原版 `ResMapPacked.bytes` 的 Base64。每个文件显式列出排序、去重的直接依赖及入口组。Core 用 `groups=[]` 表示，Lite 只剥离可选物理文件，不能删掉 Core 元数据。Full 无需联网构建基础资源目录，Android 在生成 V2 基线后照常执行离线压缩。旧 `latest.json`、`updates/{preview,release}/latest.json` 及它们引用的旧对象原样保留。

1. 发布浓缩为一个快进写入。自动补齐 AB 后验证两平台的完整映射、所有文件和组依赖，拒绝不受控制的可选资源回流，再生成不可变内容提交。固定到同一提交的资源、下载许可、代码与两条渠道清单一起签发。发布后无密钥回读四份联合目录、两平台的安装清单、下载许可及所有小型补丁。不会通过直接申请 AB 来消耗玩家额度。
2. 同一宿主允许更新核心 AB 内容、增加逻辑名、新增和重排物理包与依赖。每个旧逻辑名要继续可访问，Core 不得缩到可选组，原来多组可用的内容不能丢失任一组。路径常量只允许合规的生成字符串和新字段，旧常量的名称和值逐项保护。五项代码白名单、运行时代码、固定声音根目录与插件仍属于客户端身份。变更宿主、协议、组名或方法签名需要新版基础客户端。
3. 安装清单的 `version` 与 `root` 中的许可摘要分别标识安装内容和下载资格。两者都有同提交的签名和摘要，不能互换。Full 与 Lite 主动更新都按原生额度申请缺失的业务 AB，参见[预算入口](../WebGLPreview/quota/README.md)。地图压缩文件最大 384 KiB，解压后最大 8 MiB，最终联合签名信封最大 2 MiB。达到任一上限都会拒签。

## 构建授权与正式签名

仓库管理员在 **Settings → Secrets and variables → Actions** 配置下列 Secrets。Unity 三项使用明确授权给这版 Unity 中国编辑器、可从命令行激活的构建许可。构建结束会尝试归还该次许可。只有一个可用席位时，等当前 Unity 任务结束后再手动运行另一个平台。

| Secrets | 作用 |
| --- | --- |
| `REVGAME_UNITY_EMAIL`、`REVGAME_UNITY_PASSWORD`、`REVGAME_UNITY_SERIAL` | Unity 中国版 `2022.3.15f1c1` 无人值守构建许可 |
| `REVGAME_ANDROID_KEYSTORE_B64` | 已有发布 keystore 的 Base64 内容 |
| `REVGAME_ANDROID_STORE_PASS`、`REVGAME_ANDROID_KEY_ALIAS`、`REVGAME_ANDROID_KEY_PASS` | 该 keystore 的密码、发布密钥别名与密钥密码 |

Windows 只读 Unity 授权。正式签名放在 Android 专属步骤，签名文件在 runner 的临时目录还原并在用完后删除。保留原来的发布签名，验包步骤会输出公开证书的 SHA-256 摘要和 APK 包名版本。 [Unity 命令行授权](https://docs.unity3d.com/2022.3/Documentation/Manual/ManagingYourUnityLicense.html) · [GitHub Actions Secrets](https://docs.github.com/en/actions/how-tos/write-workflows/choose-what-workflows-do/use-secrets)

## 目标平台资源

1. 无凭据的预检在 Windows runner 上执行隔离回归，并在实际检出验证目标目录，只将其它平台的目录及对应 `.meta` 暂移到工程外。恢复时使用原文件，保留原 GUID。
2. 安装固定 c1 Editor 和该平台模块。Windows 使用 IL2CPP Build Support，Android 沿用 JDK 11.0.14.1、NDK 23.1.7779620、SDK 33、Build Tools 34.0.0 和 Unity 自带 Gradle 7.2。
3. 直接使用本次检出的 `StreamingAssets/PC` 或 `StreamingAssets/Android`。核对 `BuildManifest.json` 的平台、文件集合和摘要，再调用正式 Player（玩家运行的程序）构建。Windows 使用框架 `build.player` 的 IL2CPP 与正式设置。Android 使用 `GamePvpBuild.ExportAndroidReleaseBatch` 导出 ARM64 IL2CPP Gradle 工程，运行 `assembleRelease` 后对齐、签名。
4. 从 Windows `RevGame_Data/StreamingAssets` 或 APK `assets/` 读取实际 AB，与构建前记录的 SHA-256 核对。验包还检查原生决斗库、IL2CPP 产物及其它平台资源是否混入，通过后才上传 Actions Artifact。

## 失败后的检查

看 Actions 中最先失败的步骤。资源预检可以在配置许可前验证隔离与恢复。缺少授权或签名时，出包任务会先列出待配的 Secret 名称。下载、Unity BuildReport、Gradle 或签名失败各自保留错误边界。正式包经验证后的公开发布由现有发行流程处理。

## GameCI 个人版导入验证

在仓库的 Actions Secrets 中添加 `UNITY_LICENSE`、`UNITY_EMAIL` 和 `UNITY_PASSWORD`。`UNITY_LICENSE` 保存 Unity Hub 激活个人版后生成的 `.ulf` 文件全文，另外两项来自同一 Unity 账号。 [GameCI 个人版授权说明](https://game.ci/docs/github/activation/#personal-license)

在 Actions 中手动运行 **RevGame 规范检查**，选择 `main` 和 `editor`。该任务用 GitHub 标准 Ubuntu 托管 runner 和国际版 `2022.3.15f1` 导入工程。通过条件是 Unity 完成脚本编译并实际加载启动场景，随后生成本轮回执。通过后才进入 Windows IL2CPP 和 Android 正式签名适配。 [验证工作流](https://github.com/Yokino337088/RevGame/actions/workflows/revgame-policy.yml)

导入验证通过后，按需求单独打开 **RevGame GameCI Windows 手动出包** 或 **RevGame GameCI Android 手动出包**，从 `main` 运行。Windows 在标准托管 Windows runner 构建，Android 在标准托管 Ubuntu runner 构建。Android 沿用上文的四项签名 Secrets，验包读取成品中的应用 ID `com.Tangmen.RevGame`、桌面名称「围棋大作战」和公开证书指纹。 [Windows 出包](https://github.com/Yokino337088/RevGame/actions/workflows/revgame-gameci-personal-windows.yml) · [Android 出包](https://github.com/Yokino337088/RevGame/actions/workflows/revgame-gameci-personal-android.yml)

两个入口分别校验本轮提交里的目标 AB，记录摘要后才启动 Unity。构建完成再比对检出和实际成品，成功后从对应该平台的 Artifacts 下载。`Library` 是 Unity 的导入缓存，首次检出出现缓存提示时会执行完整导入。 [Unity 导入缓存说明](https://docs.unity3d.com/2022.3/Documentation/Manual/AssetDatabaseCustomizingWorkflow.html)

GameCI 按构建平台、Runner 系统与架构、固定编辑器镜像和项目导入配置缓存 `Library` 的导入产物与索引。Windows、Android、WebGL 的出包、导入预热和 AB 构建共用同平台的兼容前缀。iOS 的 `appleEnableProMotion` 不参与这三端的兼容指纹。精确键未命中时，Unity 以同平台的兼容缓存为起点，重导实际变动的输入。 [GitHub Actions 缓存说明](https://github.com/actions/cache#cache-action)

第一层默认使用 `revgame-import-v4`，普通 GameScripts 脚本保留路径和 .meta，正文仍参与编译层。默认代次可回退 v3。若需隔离旧导入数据库，在仓库 Settings → Secrets and variables → Actions → Variables 新设 `REVGAME_IMPORT_CACHE_EPOCH`（例如 `refresh-01`），换新值后仅恢复同代 v4。清空即回默认代次。紧急切回旧算法可设置 `REVGAME_IMPORT_CACHE_VERSION=v3`，此时忽略导入代次。删除版本变量恢复 v4。编译缓存代次 `REVGAME_CACHE_EPOCH` 独立。操作前等当前构建完成，随后可单独预热目标平台。

推送 `main` 后，规范检查按完整 Git 差异选择下游流程。普通业务和框架运行时 C#（含脚本 .meta）只走编译检查及相关回归，单独更新 PC、Android、WebGL 的 StreamingAssets 交付目录也跳过预热。源资源、Editor、插件、程序集定义、Packages、工程设置或导入工具变化时通知[三端预热工作流](https://github.com/Yokino337088/RevGame/actions/workflows/revgame-gameci-cache-warm.yml)。至少一个平台实际导入并通过回执核对，且矩阵成功结束后，才调用一次缓存维护。缓存被淘汰或仓库缓存变量更新后，可在该工作流选择 main 手动检查三端。若版本冻结后要连续打同一平台的包，可提前单独预热目标平台，直接出包仍沿用四层恢复顺序。

自动预热先检出配置与工具，用同一提交的 Git 目录树计算导入、Editor 程序集和 Bee 精确键。三项全命中时仍补齐目标平台的实际 AB、公共文件和编辑器入口目录，执行原有验包和清理。缺少任一项或探测失败时，先补齐完整工程再导入并保存缓存。统计检出耗时时应合计首次检出和补齐步骤。正式包仍走手动出包入口。预热判断不控制编译检查、资源补包或业务回归。

需要复查导入或补做单平台预热时，在 **Actions → RevGame 手动预热单平台缓存 → Run workflow** 选择 `main`，再选 `windows-cache`、`android-cache` 或 `webgl-cache`。预热只需要 Unity 许可，结束时核对目标平台的导入回执。首次构建看 `Cache saved with key`，下一次看 `Cache restored from key`。兼容前缀命中时，预热回执里的精确命中值可以是 `false`。 [手动导入工作流](https://github.com/Yokino337088/RevGame/actions/workflows/revgame-gameci-personal-smoke.yml)

Unity 在项目的 `Library/Bee` 里保存增量编译对象。Actions 缓存编译对象和 Tundra 状态，按平台及导入预热、正式包、测试包区分，Gradle 工作区及签名文件留在当次任务。Linux 容器退出后先把项目 Bee 目录的权限归还给 Runner，再执行保存。在 **Actions → Caches** 可查看实际保存的键和大小。Git 继续只存构建输入与正式发布资源，Unity `Library` 和 Bee 对象由 Actions 按需恢复和重建。 [仓库缓存](https://github.com/Yokino337088/RevGame/actions/caches)

## Revolution 自动化测试包

按当次需求手动运行 **RevGame GameCI Windows 测试包** 或 **RevGame GameCI Android 测试包**。两个平台各自构建，测试版产品名为「围棋大作战test」，Unity 应用 ID 设置为 `com.Tangmen.RevGameTest`。测试版沿用 IL2CPP 与目标平台已提交的 AB，开启 `REV_AUTOMATION` 和帧时统计。Android 复用仓库中配置的 Android 签名。 [Windows 测试包](https://github.com/Yokino337088/RevGame/actions/workflows/revgame-gameci-test-windows.yml) · [Android 测试包](https://github.com/Yokino337088/RevGame/actions/workflows/revgame-gameci-test-android.yml)

Windows 通过 `-revAutomation` 显式启动自动化桥，可加 `-revTestSession` 隔离测试会话。Android 用 Revolution.Android 选中 `com.Tangmen.RevGameTest`，由工具通过 ADB 发起带会话身份的受控启动。接入后使用 `rev_discover` 核对运行时接口，再调用自动化或性能采样。 [Revolution Android 工具](https://github.com/Yokino337088/Revolution/tree/main/Revolution.Android)


## PR 脚本编译

目标为 `main` 的 PR 触发 [RevGame 规范检查](https://github.com/Yokino337088/RevGame/actions/workflows/revgame-policy.yml)。作业先比较目标基线与 GitHub 生成的合并候选提交。分支推送比较推送前后的提交，原生库和 AB 回写比较回写提交与其父提交。涉及 Unity 脚本、编译依赖或启动场景时，使用 GameCI 个人版授权与国际版 `2022.3.15f1` 编译，并核对 RevGame 业务类型和启动场景。同一 PR 有新编译时取消旧编译。

编译输入均未变化时，作业写明跳过 Unity 并成功结束，供分支保护和同一提交的出包门禁读取。手动触发照常编译，比对范围无法确定时也执行编译。

仓库内分支可直接运行。对于外部 fork，维护者审核改动后将其提交到仓库内分支送检。仓库的分支保护应要求 `Unity 脚本编译` 检查通过后才能合并。编译失败时在对应运行的 GameCI 步骤查阅 Unity 给出的源码位置和错误码。

## 测试包的局域网预览

只在可信内网使用。电脑需安装 .NET 8 SDK、64 位 Python 3.11+ 和 Git。基础客户端要来自同一宿主、同平台、同资源基线和对应公钥。先改[允许清单](../RevPolicy/revpatch_allowlist.json)中已登记的一个方法体，再从仓库根启动以下任一命令。未登记代码和性能敏感代码一律不进热更新。

```powershell
./tools/RevPatchPreview.ps1 -Platform PC
./tools/RevPatchPreview.ps1 -Platform Android -Address 192.168.1.20 -Port 8765
```

默认读取当前 Windows 用户的 `%LOCALAPPDATA%\Revolution\RevPatch\Yokino337088.RevGame\preview.dpapi`，也可以用 `-KeyFile` 指定仓库外匹配的独立预览私钥。脚本只向指定 IPv4 提供当前平台的签名清单和摘要文件，保存规则后重编，Ctrl+C 停止。服务不会打开系统防火墙。首次运行缺依赖时使用项目忽略目录中的独立 Python 环境。

手机在同一局域网进入测试包，关闭设置，在空闲大厅运行 `热更新/快速预览 192.168.1.20 8765`。同机 PC 用 `热更新/快速预览 127.0.0.1 8765`。通过 `热更新/当前版本` 读回试用状态，重新打开相关界面，确认正常后用 `热更新/确认预览`。未确认直接退出会回退。需要重做菜单状态或重进新局时遵守业务的正常入口，不能在战斗中热切换。更多指令见[GM 速查](../../.codex/skills/revgame-development/references/gm-quick-reference.md)。

原生测试包的构建期允许 UnityWebRequest 使用明文 HTTP，此开关作用于整个测试包。RevPatch 的局域网入口另限私网或回环 IPv4、同源、无重定向、独立预览签名且资源仍为内置版。HTTP 不提供保密性，不能发送敏感内容。正式构建保留原有网络策略，关闭局域网预览能力。
