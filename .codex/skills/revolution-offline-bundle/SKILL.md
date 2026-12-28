---
name: revolution-offline-bundle
description: 处理 Revolution 内置 RevAB 的 Android 全资源离线压缩、首包体积预算、offline_android 出包、UnityFS 无损重封装、LZMA 到 LZ4 首启缓存、CRC 复核和回退。适用于安装后无需下载资源、APK 瘦身或缓存故障。仅做常规 AB 构建、RevAsset 标签分包或远程热更时走各自入口。
---

# Android 全资源离线压缩

按需查[离线首包的空间、时间和恢复代价](references/practice-size.md)。

先确认目标是减少安装下载量、降低首次等待，还是减少长期占用。三者分开量。用户只想评估时只读清单和现有交付物。出包、触发工作流和设备验收按本轮授权执行，项目自动化回归默认由 GitHub Actions 接续。

## 原生资源目录 V2 与手动检查

原生 PC/Android 启动只恢复本机，禁止自动查询版本或下载。玩家在空闲大厅手动检查、确认才传输。Core 始终内置且能兼容覆盖，Lite 只补已安装组。 先读[核心覆盖、启动顺序与回退](../revolution-revpatch/references/catalog-v2.md)。安装范围和可更新范围分别判断。不能把可替换的美术表现当成扩展代码白名单的理由。

## 选对交付方式

- **全部玩法素材随 APK 到达**，使用内置 RevAB 的 `revab-lzma-1`。保留逻辑路径、图集归属、材质、原始像素及音频编码。已有自定义路径解析器时先查所有者，不能为了启用缓存覆盖热更入口。
- 只改美术、Shader、AB 归属或映射时，先走原有同平台 RevAB 流程。只有明确涉及 RevAsset 的标签、远端预取或版本激活时才转 `revolution-revasset`。WebGL、PC 和导入预热不套 Android 交付转换。
- RevGame 先读仓库根 `AGENTS.md` 及 `.codex/skills/revgame-development/references/offline-android.md`。查出包开关也可看 [RevGame 实战](https://github.com/Yokino337088/RevGame/wiki/安卓包体优化-完整资源怎样无损压缩)。不要把项目包名、阈值或首次命中数当成框架默认值。

## 找到实际版本和责任边界

| 问题 | 先找这些入口 |
| --- | --- |
| 是否已经安装 | 查目标工程的 `Assets/Revolution/PACKAGE_VERSION.txt` 或 UPM 版本，实际查找 `RevOfflineBundles`、`RevOfflineBundleAudit` 和相邻 `Revolution.RevCLI/revautomation/offline_bundle.py`。插件内置 CLI 不能替代工程中缺少的 C# 实现 |
| 制作副本、验包 | [封装工具](https://github.com/Yokino337088/Revolution/blob/main/Revolution.RevCLI/revautomation/offline_bundle.py) 的 `prepare`、`keep_dependencies`、`verify`。框架源码中查 `Assets/Revolution/Editor/RevResourceSystem/ABTool/Pipeline/RevOfflineBundleAudit.cs` |
| 首次准备、复用、失败 | 框架 `Runtime/RevResourceSystem/Facade/RevOfflineBundles.cs` 的 `PrepareAndroidAsync`、`InspectCache`、`InstallAsync`、`Status`。加载路径最终由 `RevABLoader.BundlePathResolver` 决定。通用改动回 Revolution 源仓库，重新导出后同步 |

## 只生成和复核候选

以工程根为工作目录，以下 PowerShell 示例假定 RevCLI 与工程同级。先发现在线编辑器能力，确认编辑态。当前工程未提供相邻工具时，核对插件 `tools/Revolution.RevCLI` 中的版本与工程桥接能力再选用。用实际首屏包名替换 `ui_loading`，动态加载且未写入依赖表的首屏包再加 `--keep`。候选目录固定且必须尚不存在，已有内容先核对归属，不自动覆盖。

```powershell
$cli = "../Revolution.RevCLI"
$source = "Assets/StreamingAssets/Android"
$out = "Library/RevOfflinePreview/Android"
python "$cli/rev.py" --project . --mode live commands --live
python -B "$cli/revautomation/offline_bundle.py" $source $out --keep ui_loading
python -B "$cli/revautomation/offline_bundle.py" $source $out --verify
python "$cli/rev.py" --project . --mode live call revab.offline-preview
python "$cli/rev.py" --project . --mode live call revab.offline-status
```

1. 输入为带完整性信息的 RevAB v1 Android 目录。先验主包、全部条目与相应清单。候选留在 Assets 外，禁止覆盖仓库原包。命令非零先定位原因，不拿半成品继续验包。
2. 当前工具只处理支持的 UnityFS 8 布局。首屏依赖、源文件小于 64 KiB、超过单包 64 MiB 限制、布局不支持、净省不超过 8 KiB 等条目保持原文件。交付清单记录原件、交付文件和展开内容身份。文件 SHA-256 改变时必须还原核对节点和数据，不能只凭文件变小判断无损。
3. 预览接单后仅轮询 `revab.offline-status`，直至 `running=false`。要求 `passed=true`、`total=verified>0` 且 `error` 为空。Unity 以原 CRC 执行 LZMA → LZ4 → 未压缩两次转码。`GetCRCForAssetBundle` 读旁车清单，不能证明临时缓存可解。第二次转换只在复核时执行。结束后按项目规定清理本轮临时副本。

## 接入启动和排错

加载页及其依赖先就绪。只由一个启动流程在首次大批读表前 `await RevOfflineBundles.PrepareAndroidAsync(progress, token)`。进度按缓存包数计算，重复调用可能直接返回，不用它代替等待首个任务。只读 APK 的本地 `jar:file:`；原生操作结束后才清理输入。缓存位于 `persistentDataPath/RevOffline/lz4-v1`，按发行文件摘要命名。完整文件和本地摘要匹配才可复用，安装中断可在下次准备时重建。取消后状态回到 idle 并向调用者传递取消。所有包就绪才接管路径。

在受托的 Android 开发包中，GM 面板或项目 RevMCP 调用 **`资源/离线首包状态`**，无参数。先 `rev_discover` 核对注册。`idle` 查平台、调用时机、取消和已有解析器；`builtin` 查本地根和清单标记；`preparing` 等待；`ready` 查 `active=total` 且 `created+reused=total`；`fallback` 查空间、摘要、CRC 与解析器冲突，仍读 APK 原生包。不能将 fallback 计为缓存成功。

交付时按同一平台、包型和资源指纹报告业务 AB、完整资源目录、签名 APK 及缓存占用，注明实测或估算。验证时覆盖断网冷启、二启、中断、损坏、升级和低空间，保留存档。编辑器转码不能替代真机结果。详见 [框架教程](https://github.com/Yokino337088/Revolution/wiki/Android离线资源压缩与首次启动缓存)。
