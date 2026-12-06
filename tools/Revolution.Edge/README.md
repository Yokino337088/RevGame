# Revolution Edge

在你已经打开的 Edge 中采集网页与媒体，并用 RevMCP、RevGM 和实际浏览器输入测试 WebGL。采集结果包括标题、正文片段、选区、链接、视频入口、加载时间和资源记录。面板可导出 JSON，普通直链媒体可交给 Edge 下载，流媒体清单以链接呈现。

## 安装与配对

1. 打开 `edge://extensions`，启用「开发人员模式」，选择「加载解压缩的扩展」，打开包含 `manifest.json` 的本目录。
2. 在 Revolution 仓库根运行下面的命令。使用 Python 3.10 或更新版本。

   ```powershell
   $endpoint = Join-Path $env:TEMP 'RevolutionEdge/runtime.json'
   py -3 Revolution.RevMCP/rev_mcp.py --runtime-endpoint $endpoint edge-bridge
   ```

3. 在已经打开的 Edge 转到被测标签。把终端给出的 `edge-pair.txt` 内容粘贴进扩展并点「配对」。需要模拟输入时勾选「允许向此标签页发送玩家输入」，点「绑定此标签页」。Edge 会在绑定期间显示调试提示，测坐标和性能时使用此时的视口。
4. 在 Codex 里用 Revolution 的 `rev_bind` 绑定项目，`runtimeEndpoint` 填上面的 `runtime.json` 绝对路径。先 `rev_discover` 发现实际能力，再使用 `rev_call` 或 `rev_run`。终端可通过 `rev_mcp.py --runtime-endpoint $endpoint --full call game web.target` 查询同一个端点。

普通网页可以直接在面板选择「采集此页」。RevMCP 的 `web.capture` 读取已绑定页面。配对和输入限于当前 Edge 文档，面板关闭后仍可测试。刷新、跳转、关闭标签后需要重新绑定。结束时在扩展里解绑，并在本机转发终端按 Ctrl+C。

## 浏览器输入和游戏断言

先用 `web.viewport` 读取 CSS 视口和实际画布矩形。坐标以当前页面可见区域左上角为原点。用 `web.input` 的 `steps` 按顺序发送输入。

| 步骤 | 参数 |
| --- | --- |
| `move`、`click`、`mouseDown`、`mouseUp` | `x`、`y`。可用 `button` 选择按钮，`clickCount: 2` 发双击。按下、移动、抬起组成拖拽。 |
| `wheel` | `x`、`y`、`deltaX`、`deltaY`，单位为 CSS 像素。 |
| `keyPress`、`keyDown`、`keyUp` | DOM 键名 `key`，如 `Tab`、`ArrowLeft`、`a`。组合键用顺序按下和释放。具体键位可填 `code` 和 `keyCode`。 |
| `text` | 向当前焦点处插入 `text`，支持中文。 |
| `touchStart`、`touchMove`、`touchEnd`、`touchCancel` | 开始和移动传 `points`，每个触点有 `id`、`x`、`y`。手势移动时触点 ID 保持一致。 |
| `wait` | 等待 `ms`，一次调用内的等待合计最多 15 秒。 |

```json
{
  "target": "game",
  "action": "web.input",
  "arguments": {
    "steps": [
      {"type": "click", "x": 120, "y": 96},
      {"type": "text", "text": "测试输入"},
      {"type": "keyPress", "key": "Tab"}
    ]
  },
  "expect": [{"path": "/data/dispatched", "equals": 3}]
}
```

把输入和 GM 检查放在同一个 `rev_run` 里。以 RevGame 为例，用 `RevGame/流程状态` 查大厅或战斗，发送输入后读取实际状态，在 `finally` 用游戏的复位命令回收。调用 `web.frames.start` 和 `web.frames.stop` 获得实际画布的 FPS、P95/P99 帧间隔与绘制回调统计。采样时保持该标签页可见，用 `valid` 判断统计是否有效，并把 `web.frames.cancel` 放进 `finally`。

RevGame 正式 Pages 构建在 [测试入口](https://yokino337088.github.io/RevGame/automation/) 运行独立会话，与普通试玩共用构建文件和 AB。普通网页仍可使用采集与页面输入。

配对文件只供本机使用。浏览器通过回环地址连接 RevMCP，输入只发送给已绑定且允许输入的文档。结束时扩展会抬起本次按下的键和按钮并释放 Edge 调试连接。

[Microsoft Edge 侧加载说明](https://learn.microsoft.com/en-us/microsoft-edge/extensions/getting-started/extension-sideloading) · [浏览器输入协议](https://chromedevtools.github.io/devtools-protocol/tot/Input/)
