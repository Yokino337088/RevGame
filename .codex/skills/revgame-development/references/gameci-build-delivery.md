# 用 GitHub GameCI 交付 Unity 包

日常在在线 Editor 完成功能、画面和规则验收，通过后按授权直接提交并推送。**本轮生成的新版目标平台 AB 和清单随对应改动一并推送。** 测试包和正式包由用户在 GitHub Actions 选定提交后手动生成。本机 Player 出包和代触发游戏流水线按本轮明确委托执行。 [最高交付规范](../../../../AGENTS.md#最高交付规范)

## 选择入口

| 平台 | 测试包 | 正式包 |
| --- | --- | --- |
| Android | [安卓测试包](../../../../.github/workflows/revgame-gameci-test-android.yml) | [安卓正式包](../../../../.github/workflows/revgame-gameci-personal-android.yml) |
| Windows | [Windows 测试包](../../../../.github/workflows/revgame-gameci-test-windows.yml) | [Windows 正式包](../../../../.github/workflows/revgame-gameci-personal-windows.yml) |
| WebGL | [WebGL 测试包](../../../../.github/workflows/revgame-gameci-test-webgl.yml) | [WebGL 正式包](../../../../.github/workflows/revgame-gameci-personal-webgl.yml) |

规则检查和 PR 脚本编译走原 CI。测试包构建启用项目的自动化和帧时间能力，正式包用各自的发布配置。WebGL 产物含浏览器入口、Wasm、构建报告及 WebGL AB。用户手动启动 WebGL 正式包后，验包通过会自动更新 `gh-pages` 并核对试玩站。 [WebGL 交付](webgl-delivery.md)

## 从提交验到最终下载包

1. 推送已验的源码与资产，以及本轮生成的目标平台 AB、相应的映射和清单。按平台核对 `Assets/StreamingAssets/<平台>` 里发布的文件与 SHA-256。现有 GameCI 构建 Player 时直接使用所选提交里的该平台 AB。交付范围内需刷新的平台先备齐匹配资源再交接。
2. 由用户手动启动目标分支对应的工作流。验包时确认运行记录的 `head_sha` 与选择的提交一致，核对构建、验包和上传的终态。上传前检查 APK 或 Player 内同一批目标 AB 的字节，并排除其他平台的包。
3. 发布下载链接前核对产物名、构建报告、Build ID、Unity、脚本后端、目标架构和测试能力。Android 同时检查实际应用 ID 与签名。WebGL 核对 `index.html` 引用的构建文件、Wasm 和网页启动配置里的产品名。核对下载产物摘要。跨 Windows 本地检出和云端时，清单 JSON 可能出现 CRLF/LF 差异，对照选定提交的 Git 文件，再逐项比较 AB 文件的实际字节。
4. 把测试运行时的 Build ID 与构建报告对应，再进入隔离真机或独立 Player 测试。Editor、桌面独立包、安卓和浏览器各自报告。需要长期保存的证据遵循项目验收目录约定。

三个 GameCI 正式包入口在启动 Unity 前，用本轮提交的完整 SHA 查询 `main` 推送已有的规范、离线规则、决斗预测和 Unity 脚本编译结果。两条原有流水线和指定任务全部成功才开始正式出包。检查失败、仍在运行或缺少结果时，打开该门禁的 Actions 摘要查看对应链接，确认同一提交的常规 CI 通过后重试正式包。[正式包 CI 门禁](../../../../.github/workflows/revgame-release-checks.yml)

常规规范检查同时运行验包和发布门禁的工具测试。Windows 决斗回归后会运行围棋服务离线测试，覆盖读秒、状态、Agent 和战术搜索。联机和 Player 的实际行为仍走各自的验收入口。[常规规范检查](../../../../.github/workflows/revgame-policy.yml)

2026-11-28 的安卓测试包先核对提交中的 241 个目标清单文件。下载后由构建报告、APK 的 ARM64 IL2CPP、包内 AB 与 SHA-256 再次闭环。Windows 本地清单文本与云端文件的换行差异，通过已提交的原始内容得到确认。 [实际 GameCI 验包](https://github.com/Yokino337088/RevGame/actions/runs/46143115278) · [安卓测试与布局](android-build-and-mobile-ui.md)
