# Revolution Edge

在你已经打开的 Edge 中采集网页与媒体，并用 RevMCP、RevGM 和实际浏览器输入测试 WebGL。采集结果包括标题、正文片段、选区、链接、视频入口、加载时间和资源记录。面板可导出 JSON，普通直链媒体可交给 Edge 下载，流媒体清单以链接呈现。

## 安装与配对

1. 打开 `edge://extensions`，启用「开发人员模式」，选择「加载解压缩的扩展」，打开包含 `manifest.json` 的本目录。
2. 在 Revolution 仓库根运行下面的命令。使用 Python 3.10 或更新版本。

   ```powershell
   $endpoint = Join-Path $env:TEMP 'RevolutionEdge/runtime.json'
   py -3 Revolution.RevMCP/rev_mcp.py --runtime-endpoint $endpoint edge-bridge
   ```

3. 在已经打开的 Edge 打开扩展，把终端给出的 `edge-pair.txt` 内容粘贴进去并点「配对」。配对成功后即可管理测试标签页。要接入当前网页的输入或 GM，请点「绑定此标签页」，输入测试同时勾选「允许向此标签页发送玩家输入」。想让计划以后自动绑定同一网站的测试标签页，可同时勾选「允许自动绑定此网站的测试标签页」，完成 Edge 的站点授权。这个授权只在本轮配对的会话内用于自动绑定。
4. 在 Codex 里用 Revolution 的 `rev_bind` 绑定项目，`runtimeEndpoint` 填上面的 `runtime.json` 绝对路径。先 `rev_discover` 发现实际能力，再使用 `rev_call` 或 `rev_run`。终端可通过 `rev_mcp.py --runtime-endpoint $endpoint --full call game web.target` 查询同一个端点。

普通网页可以直接在面板选择「采集此页」。RevMCP 的 `web.capture` 读取已绑定页面。刷新、跳转和关页会撤销旧文档绑定，配对仍可管理浏览器标签页。面板关闭后可以继续测试。结束时在扩展里点「断开连接」，再在本机转发终端按 Ctrl+C。

## 自动打开和管理标签页

| 动作 | 用法 |
| --- | --- |
| `web.tab.open` | 给出 `url`。默认在配对时的 Edge 窗口开页，`active: false` 在后台打开，`newWindow: true` 在现有 Edge 会话中新建窗口。返回 `tabId`。 |
| `web.tabs.list`、`web.tab.state` | 列出这一轮创建或手动加入的标签页。按 `tabId` 查询加载状态、地址、窗口及缩放。使用 `until` 等待 `status` 为 `complete`，并按需要核对最终地址。 |
| `web.tab.activate`、`web.tab.bind` | 激活标签页或把它设为当前游戏测试目标。激活时可加 `focusWindow: true`。绑定到已批准的网站后，设置 `waitFor: "revolution"` 可等待实际 WebGL 页内测试桥就绪。 |
| `web.tab.navigate` | `mode` 取 `url`、`back`、`forward` 或 `reload`。直接打开地址需填写 `url`，刷新可加 `bypassCache: true`。执行导航后可重新绑定已授权的新文档。 |
| `web.tab.duplicate`、`web.tab.move` | 复制测试标签页，或用 `index` 重排位置。要移动到本轮的其他窗口，填写其 `windowId`。 |
| `web.tab.configure`、`web.tabs.group` | 用 `pinned`、`muted`、`zoom` 设置固定、静音或按标签页缩放。指定 `tabIds` 可以分组，`grouped: false` 解除分组。 |
| `web.tab.close` | 关闭计划指定的 `tabId`。计划可直接回收自己创建的标签页，关闭用户手动加入的已有页时在该步传 `confirm: true`。 |

计划可以从浏览器配对后直接开始。在扩展面板授权目标网站后，下面的计划会打开网页，等 Revolution 桥接就绪，再读取新文档的 GM 目录。关闭步骤放在 `finally` 中，失败时也会回收本轮创建的页面。

```json
{
  "name": "通过 Edge 打开 RevGame 并读取流程状态",
  "steps": [
    {"id": "page", "target": "game", "action": "web.tab.open", "arguments": {"url": "https://yokino337088.github.io/RevGame/automation/", "active": true}},
    {"target": "game", "action": "web.tab.bind", "arguments": {"tabId": {"$ref": "page#/data/tabId"}, "waitFor": "revolution"}},
    {"target": "gm", "action": "RevGame/流程状态"}
  ],
  "finally": [
    {"target": "game", "action": "web.tab.close", "arguments": {"tabId": {"$ref": "page#/data/tabId"}}, "expect": [{"path": "/data/closed", "equals": true}]}
  ]
}
```

未授权的网站仍可开页和关页，采集、输入和 GM 需要有效的页面绑定。测试页跳转到另一网站时，以最终地址所在网站的授权为准。浏览器自己的设置页和其他未加入测试的标签页保留给用户处理。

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

[Microsoft Edge 支持的扩展接口](https://learn.microsoft.com/en-us/microsoft-edge/extensions/developer-guide/api-support) · [标签页 API](https://developer.chrome.com/docs/extensions/reference/api/tabs) · [浏览器输入协议](https://chromedevtools.github.io/devtools-protocol/tot/Input/)
