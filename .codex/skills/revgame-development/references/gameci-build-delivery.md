# 用 GitHub GameCI 交付 Unity 包

在原始 RevGame Unity 工程完成开发验收并构建本机目标平台的 AB（AssetBundle）。**本机同版 AB 与本轮源码和源资产一起推送，GitHub Actions 补齐其他尚缺同版产物的平台。** 测试包和正式包由用户在 GitHub Actions 选定提交后手动生成。本机 Player 出包和代触发游戏出包按本轮明确委托执行。 [最高交付规范](../../../../AGENTS.md#最高交付规范)

## 选择入口

| 平台 | 测试包 | 正式包 |
| --- | --- | --- |
| Android | [安卓测试包](../../../../.github/workflows/revgame-gameci-test-android.yml) | [安卓正式包](../../../../.github/workflows/revgame-gameci-personal-android.yml) |
| Windows | [Windows 测试包](../../../../.github/workflows/revgame-gameci-test-windows.yml) | [Windows 正式包](../../../../.github/workflows/revgame-gameci-personal-windows.yml) |
| WebGL | [WebGL 测试包](../../../../.github/workflows/revgame-gameci-test-webgl.yml) | [WebGL 正式包](../../../../.github/workflows/revgame-gameci-personal-webgl.yml) |

规则检查和 PR 脚本编译走原 CI。测试包构建启用项目的自动化和帧时间能力，正式包用各自的发布配置。WebGL 产物含浏览器入口、Wasm、构建报告及 WebGL AB。用户手动启动 WebGL 正式包后，验包通过会自动更新 `gh-pages` 并核对试玩站。 [WebGL 交付](webgl-delivery.md)

## 从提交验到最终下载包

1. 推送源码、源资产和已验收的本机平台 AB。GameCI 使用所选提交里的目标平台 AB。从包含该平台同版资源的提交出包，先核对 `Assets/StreamingAssets/<平台>` 的版本、构建清单和 SHA-256。
2. 由用户手动启动目标分支对应的工作流。验包时确认运行记录的 `head_sha` 与选择的提交一致，核对构建、验包和上传的终态。上传前检查 APK 或 Player 内同一批目标 AB 的字节，并排除其他平台的包。
3. 发布下载链接前核对产物名、构建报告、Build ID、Unity、脚本后端、目标架构和测试能力。Android 同时检查实际应用 ID 与签名。WebGL 核对 `index.html` 引用的构建文件、Wasm 和网页启动配置里的产品名。核对下载产物摘要。跨 Windows 本地检出和云端时，清单 JSON 可能出现 CRLF/LF 差异，对照选定提交的 Git 文件，再逐项比较 AB 文件的实际字节。
4. 把测试运行时的 Build ID 与构建报告对应，再进入隔离真机或独立 Player 测试。Editor、桌面独立包、安卓和浏览器各自报告。需要长期保存的证据遵循项目验收目录约定。

三个 GameCI 正式包入口在启动 Unity 前，确认本轮提交已有匹配源码的 Windows 决斗库，再用完整 SHA 查询 `main` 已有的规范、离线规则、决斗预测和 Unity 脚本编译结果。普通提交使用 push 回执，DLL 和 AB 的机器人提交使用同步完成后显式启动的常规 CI。检查失败、仍在运行或缺少结果时，打开门禁摘要查看对应链接，确认同一提交的常规 CI 通过后重试正式包。[正式包 CI 门禁](../../../../.github/workflows/revgame-release-checks.yml)

常规规范检查同时运行验包和发布门禁的工具测试。Windows 决斗回归后会运行围棋服务离线测试，覆盖读秒、状态、Agent 和战术搜索。联机和 Player 的实际行为仍走各自的验收入口。[常规规范检查](../../../../.github/workflows/revgame-policy.yml)

## GameRes 推送后自动补齐三端 AB

1. **在原工程制作与验收。** RevCLI `--mode live` 负责编辑、导入、项目资源预检、编译和进出 Play，RevMCP 负责 Play 业务断言与清理。禁止为打 AB 另开 Unity 工程、复制工程或使用临时检出。现有包尚未包含本轮变更时，开发期画面和绑定验收可以沿用项目的 Editor 直读模式，结束后恢复测试前的模式。
2. **在本机构建并核对一个目标平台。** 暂存本轮源码、源资产和配套 `.meta`，保留其他本地改动。资源绘制和分包标记就绪后，运行项目资源预检与发布用字库覆盖检查。先记录 `local-input`，再在同一个目标构建、检查映射并发布。以下以 Android 为例，Windows 的 Target 用 `StandaloneWindows64`，平台目录用 `PC`，WebGL 两处都用 `WebGL`。

   ```powershell
   $revCli = "RevGame_Client/UnityProject/Revolution.RevCLI/rev.py"
   $unityProject = "RevGame_Client/UnityProject/RevGame.Unity"
   python -B tools/font-subset.py --check-resources
   python $revCli --project $unityProject --mode live call game.resources.validate
   $resourceVersion = python -B tools/UnityCI/release_asset_bundles.py local-input
   python $revCli --project $unityProject --mode live ab build-incremental --target Android
   python $revCli --project $unityProject --mode live ab check-map --target Android
   python $revCli --project $unityProject --mode live ab publish-incremental --target Android
   python -B tools/UnityCI/release_asset_bundles.py stamp-local Android $resourceVersion
   ```

   资源版本工具使用 Python 3.11 或更新版本。逐条确认命令成功再继续。构建前后的资源指纹须相同。将该平台的正式目录、构建清单、配套 `.meta` 以及本次生成的公共资源映射和路径常量随已暂存的源码一起提交。运行 RevPolicy `--staged` 后推送 `main`。

3. **只在云端补缺的目标。** 「RevGame 自动补齐三端资源包」复验已提交的本机产物，从同一源码提交构建缺包、坏包或版本落后的目标。发布时合验三端和公共映射。已验过的本机产物保持原字节，机器人回写本轮补建的平台。
4. **看实际发布结果。** 核对扫描列出的平台、云端构建、`汇齐同版 AB 并运行 RevPolicy` 与最终推送结果。用回写提交的 `RevGame-AB-Source` 核对同一源码，确认三端清单和文件完整，并确认本机发布的目标包未被覆盖。构建期间 `main` 前进时跟到新一轮检测和实际回写。需要真 AB 冷启动时，在原工程用对应目标的同版产物复验。

自动检测的资源指纹覆盖 `GameRes`、`GameShader` 和两者的目录 `.meta`。旧清单以最近一次资源变更前后的实际包判断。确实涉及指纹范围外的构建输入时，可以在同一工作流手动发起三端构建。手动运行用 `publish=true` 回写，用 `publish=false` 只验包。 [自动补包工作流](../../../../.github/workflows/revgame-asset-bundles.yml)

GameCI 复用 Revolution 的 AB 构建、映射检查和发布入口，并保留 RevGame 的图集归属、章节依赖、字体和音频校验。发布任务核对三端的构建目标、依赖、SHA-256、`.meta`、公共映射和 RevPolicy。

AB 任务按实际提交的 GameRes 文案检查字形覆盖，再在 Unity 内核对字库摘要、导入结果和清单中的字形。新增文案报告缺字时，运行项目的 `python tools/font-subset.py` 并提交新字库与清单后再补包。

补包可读取同平台、同编辑器镜像及同项目配置的正式出包导入缓存，Unity 按本次检出重新核对资源。音频体积仍逐包按实际时长检查，Windows 和 Android 使用原 Vorbis 预算，WebGL 使用已入库 AAC 包和云端复测校准的预算。

需要继续出正式 Player 时，从含目标平台同版 AB、且常规 CI 已通过的 `main` 提交启动对应工作流。首次推送和补包回写之间，其他平台可能还缺本轮资源。

## 同步 Windows 决斗内核

每次推送 `main` 时，内核同步工作流对 C++ 文件、CMake、生成器和配置数据取 Git 指纹。摘要匹配时结束检查。需要刷新时，生成两端配置、分别用 MSVC 和 Linux C++ 编译并跑 CTest，再比较同一段 128 帧录像的滚动摘要。Windows 继续用新 DLL 验证 C# 桥。写入步骤重新核对当前 `main`，正常推送 `Plugins/RevGameCore/x86_64/RevGameCore.dll`、必要的生成配置和 `WindowsBuild.json`。在 Actions 可手动重试内核同步，原生构建和正式 Player 出包各有入口。 [Windows 内核同步](../../../../.github/workflows/revgame-native-windows.yml)

## 一次出全平台包并附到 Releases

在 Actions 从 `main` 手动启动「RevGame 全平台总出包并发布到 Releases」。通过正式包门禁后，先固定指向本轮源码的 Release 标签，再并行运行 Windows、Android 和 WebGL 的正式包、测试包以及 Windows、Linux 两份服务端构建。Chromium 首屏观察只等待 WebGL 正式成品。八份包齐全后，发布任务复用本轮标签创建或继续草稿、上传附件，核对 GitHub 返回的字节数和 SHA-256 后公开该条 Release。说明和清单记录源码 SHA、Build ID 和本次 Actions 链接。随后「发布到 GitHub Pages」取同一次运行的 WebGL 正式成品，更新试玩站并从公网回读本版首页和资源清单。 [全平台总出包](../../../../.github/workflows/revgame-bundle-release.yml) · [WebGL 发布验收](webgl-delivery.md#github-pages-发布)

发布日志出现 `Resource not accessible by integration` 时，先看当前令牌的 `Contents` 权限、本轮标签的实际提交，以及请求有没有显式设置 `target_commitish`。构建期间 `main` 可能前进，其中的工作流变化会让 GitHub 对显式历史目标检查额外权限。已验收成品仍在原运行且未过期时，核对同一运行、同一 SHA 和实际标签，再恢复最终发布任务。发布脚本会再次回读远端附件摘要。 [Release API 的标签和权限规则](https://docs.github.com/en/rest/releases/releases#create-a-release)

首轮总出包用时 47 分 26 秒。当时所有测试包都等待正式包完成，关键路径经过 Windows 正式包和 WebGL 测试包。拆除这层等待后，以同轮实际作业时长重排，估算约 25 分钟。新的 GameCI 检出范围只含 Unity 工程与验包工具。两种包型共用平台资源导入缓存，各自复用同包型的 Bee 增量对象。实际总用时从新运行的门禁开始量到 Release 公开，同时记录排队、拉镜像和缓存用时。 [47 分 26 秒的实际运行](https://github.com/Yokino337088/RevGame/actions/runs/47109127767)

2026-11-28 的安卓测试包先核对提交中的 241 个目标清单文件。下载后由构建报告、APK 的 ARM64 IL2CPP、包内 AB 与 SHA-256 再次闭环。Windows 本地清单文本与云端文件的换行差异，通过已提交的原始内容得到确认。 [实际 GameCI 验包](https://github.com/Yokino337088/RevGame/actions/runs/46143115278) · [安卓测试与布局](android-build-and-mobile-ui.md)
