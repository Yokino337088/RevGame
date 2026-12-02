# RevGame 安卓真机测试台

📱 先把下面的两个程序准备好。电脑运行接线服务，手机安装 **Revolution 测试台**。两端都随 RevGame 仓库提供。保留 `Revolution.Android` 与项目中的 `Revolution.RevMCP`、`Revolution.RevCLI` 同级，接线器和 Agent 会使用这些已入库的模块。

| 你要做的事 | 本目录里的文件 |
| --- | --- |
| 在 Windows 启动接线服务 | [Android_APP/start-test-service.cmd](Android_APP/start-test-service.cmd) |
| 在手机安装 Revolution 测试台 1.2 | [Android_APP/dist/Revolution-Android-Test-Companion.apk](Android_APP/dist/Revolution-Android-Test-Companion.apk) |
| 让 RevMCP 采当前交火的 30 秒 | [Android_APP/examples/android-performance.json](Android_APP/examples/android-performance.json) |

## 第一次连接

1. **电脑双击 `start-test-service.cmd`。** 需要 Python 3.10 或以上。缺少证书依赖时，启动脚本在自己的 `.venv` 里准备依赖。窗口显示电脑的 IPv4、监听端口和首次配对信息。默认端口是 `18767`。
2. **手机装两个 APK。** 将表里的测试台 APK 传到 Android 8.0 或以上的手机，用系统安装器打开。还要安装实际要测的 RevGame Android 测试包，例如包名为 `com.Tangmen.RevGameTest` 的内部构建。该游戏包需已开启自动化。
3. **手机打开「Revolution 测试台」并选择 RevGame 测试版。** 手机与电脑处在能互相访问的局域网。选择「局域网 HTTPS」，输入电脑窗口显示的 IP 和端口，再点「连接电脑」。首次核对指纹和本轮八位码，再授权。
4. **勾选「请求隔离测试存档」，点「启动测试游戏」。** 若旧实例还在运行，先从游戏正常退出。等测试台显示「Agent 已可接入」。电脑终端随后提供经身份核对的私有 `runtime.json` 路径。
5. **让 Agent 绑定游戏。** `rev_bind` 的 `project` 填本机 `RevGame_Client/UnityProject/RevGame.Unity` 的绝对路径，`runtimeEndpoint` 填步骤 4 的文件路径。用 `rev_discover` 查看实际动作，先查 `runtime.identity` 和 `runtime.android.device`；核对运行包、Build ID、设备和前台状态后再进交火。只传文件路径，凭据留在本机文件里。

🌐 手机可用 Wi-Fi，电脑也可接同一路由器的网线。手机经局域网 HTTPS 主动连电脑，接到工单后再通过手机自身的回环 HTTP 交给游戏。局域网模式无需开启 USB 调试。电脑选错网卡时，从 RevGame 仓库根打开 PowerShell，按实际网卡 IP 启动。

```powershell
.\RevGame_Client\UnityProject\Revolution.Android\Android_APP\start-test-service.cmd --listen 192.168.1.20 --port 18767
```

## 开始采样

🎮 **在游戏前台开打以后再采。** 手机上可选择在游戏显示悬浮窗，经系统授权后打开「性能采样」，再点「开始 30 秒采样」。Agent 可以读取该轮 `runtime.performance.state` 的同一 `runId`。需要 Agent 创建测量时，用 `rev_run` 执行随附的计划。一轮只从一个入口开始。

无插件环境可在 RevGame 仓库根运行项目内的 RevMCP。把 `$endpoint` 赋为电脑本轮输出的绝对路径。

```powershell
$project = (Resolve-Path '.\RevGame_Client\UnityProject\RevGame.Unity').Path
$mcp = '.\RevGame_Client\UnityProject\Revolution.RevMCP\rev_mcp.py'
$plan = '.\RevGame_Client\UnityProject\Revolution.Android\Android_APP\examples\android-performance.json'
py -3 $mcp --project $project --runtime-endpoint $endpoint --full run $plan
```

🧪 随附计划采**当前前台**，先预热 3 秒，再收 30 秒。用它验证接线时，要保证游戏一直处在目标战况。普通回合来不及持续 30 秒时，用 RevMCP 计划选更短的完整窗口。报告同时读平均 FPS、P95、P99、最长帧和样本数。验证结束后把隔离战斗退回大厅，再从测试台断开。电脑服务可继续等下一个会话，按 Ctrl+C 可退出。 [RevGame Wiki · 性能优化导论](https://github.com/Yokino337088/RevGame/wiki/%F0%9F%A7%AD-%E6%80%A7%E8%83%BD%E4%BC%98%E5%8C%96%E5%AF%BC%E8%AE%BA)

## 随库版本

本目录的 `Android_APP` 与 `revandroid` 来自 Revolution 提交 `5c163a8`。`revandroid` 是接线服务共享的 Android 适配模块，启动时从相邻目录导入。`Android_APP/README.md` 保留框架说明，其中以框架仓库根为起点的命令，在 RevGame 中按上面的路径执行。 [上游源码与说明](https://github.com/Yokino337088/Revolution/tree/5c163a80a98677bd8901e094738b516e6af2e384/Revolution.Android/Android_APP) · [上游 MIT 许可](https://github.com/Yokino337088/Revolution/blob/5c163a80a98677bd8901e094738b516e6af2e384/LICENSE)

随库测试台 APK 的 SHA-256 为 `39b487398bfb2e6f0e1f24416f440e3fe3b77becaebe855fa1bacf194f557d0a`。本机 `.venv`、Android 构建缓存和每轮授权资料由各自的工具管理。
