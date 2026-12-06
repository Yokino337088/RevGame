# Revolution Edge

在你已经打开的 Edge 中采集网页与媒体，并用 RevMCP、RevGM 和实际浏览器输入测试 WebGL。采集结果包括标题、正文片段、选区、链接、视频入口、加载时间和资源记录。面板可导出 JSON，普通直链媒体可交给 Edge 下载，流媒体清单以链接呈现。

## 安装与配对

1. 打开 `edge://extensions`，启用「开发人员模式」，选择「加载解压缩的扩展」，打开包含 `manifest.json` 的本目录。
2. 在 Revolution 仓库根运行下面的命令。使用 Python 3.10 或更新版本。

   ```powershell
   $endpoint = Join-Path $env:TEMP 'RevolutionEdge/runtime.json'
   py -3 Revolution.RevMCP/rev_mcp.py --runtime-endpoint $endpoint edge-bridge
   ```

3. 在已经打开的 Edge 打开扩展，把 `edge-pair.txt` 中的本机凭据配对一次。首次到要测试的网站时，勾选「记住此网站的测试授权」并按需要勾选玩家输入，再绑定。设备认证和站点许可保存在扩展的本地存储。以后在同一连接目录重启 RevMCP，`edge-device.json` 保持回环端口和设备凭据，扩展会自动恢复连接；已提交过的动作不会被重放。
4. 在 Codex 里用 Revolution 的 `rev_bind` 绑定项目，`runtimeEndpoint` 填上面的 `runtime.json` 绝对路径。先 `rev_discover` 发现实际能力，再使用 `rev_call` 或 `rev_run`。终端可通过 `rev_mcp.py --runtime-endpoint $endpoint --full call game web.target` 查询同一个端点。

普通网页可以直接在面板选择「采集此页」。文档刷新或跳转时，旧 documentId 立即失效。原目标仍在已授权站点时，下次操作重新取得真实文档；跨站后需要该站点已有的授权。面板关闭后可继续测试。用 `web.tab.release` 归还当前测试页，保留一次认证；面板的「断开连接」用于清除本机扩展的认证。

开发目录已有扩展时可用 `web.extension.reload` 让它自行重载，先收到回执再重载。初次升级旧版本可在同一已安装扩展的 `upgrade.html` 迁移已有认证；找不到旧认证时可以选择本机配对文件。运行时会重新发布真实目录，网页本身不持有扩展配对凭据。

## 自动打开和管理标签页

| 动作 | 用法 |
| --- | --- |
| `web.tab.open` | 给出 `url`。默认在配对时的 Edge 窗口开页，`active: false` 在后台打开，`newWindow: true` 在现有 Edge 会话中新建窗口。返回 `tabId`。 |
| `web.tabs.list`、`web.tab.state` | 列出已管理及网站获准的标签，按 `tabId` 读加载状态、网址和活跃状态。 |
| `web.tab.bind`、`web.tab.release` | 用已打开的标签 ID 或完整 `url` 选择测试目标，原位置交付文档。设 `waitFor: "revolution"` 可等到游戏桥。释放归还当前调试连接和后台调度权。 |
| `web.tab.navigate` | `mode` 取 `url`、`back`、`forward` 或 `reload`。可用 `rebind: true` 在新文档完成授权与绑定后回报；激活与置前台仍是单独的动作。 |
| `web.tab.duplicate`、`web.tab.move` | 复制测试标签页，或用 `index` 重排位置。要移动到本轮的其他窗口，填写其 `windowId`。 |
| `web.tab.configure`、`web.tabs.group` | 用 `pinned`、`muted`、`zoom` 设置固定、静音或按标签页缩放。指定 `tabIds` 可以分组，`grouped: false` 解除分组。 |
| `web.tab.close` | 关闭计划指定的 `tabId`。计划可直接回收自己创建的标签页，关闭用户手动加入的已有页时在该步传 `confirm: true`。 |

计划可以从已经打开的 Edge 继续。下面的计划在原窗口后台打开正式试玩地址，自动完成绑定，再查询游戏状态。已有同网址标签时可改用 `web.tab.bind` 的 `url` 或确定的 `tabId`，最后释放绑定即可。

```json
{
  "name": "通过 Edge 打开 RevGame 并读取流程状态",
  "steps": [
    {"id": "page", "target": "game", "action": "web.tab.open", "arguments": {"url": "https://yokino337088.github.io/RevGame/", "active": false, "bind": true, "waitFor": "revolution"}},
    {"target": "game", "action": "game.snapshot"}
  ],
  "finally": [
    {"target": "game", "action": "web.tab.close", "arguments": {"tabId": {"$ref": "page#/data/tabId"}}, "expect": [{"path": "/data/closed", "equals": true}]}
  ]
}
```

正式试玩地址按普通玩家方式启动。对已授权的 RevGame 页面发起测试绑定时，扩展在同一个标签的原网址准备隔离启动，必要时只刷新一次该网页。Unity 测试实例使用内存文件系统。旧的 `/automation/` 地址仍可运行原有用例。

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

普通网页先用 `web.dom.snapshot` 找出控件、焦点与视口，再使用 `web.dom.act` 点击、聚焦、填写、勾选、选择或滚动。画布操作继续用原生 `web.input`。游戏测试优先读 `game.snapshot` 或 GM `RevGame/状态快照`，再根据真实阶段决定下一步，相关章回或模式需要更细数据时读其专用状态。

后台功能验证用 `web.target` 确认可见性，再通过快照的帧号、模拟时钟和业务断言确认游戏推进。隐藏的 WebGL 隔离 Player 只在短租约内用受浏览器调度的计时器运行；解绑时归还。真实绘制帧率基准仍使用实际可见画布上的 `web.frames.start`、`web.frames.stop`，结束时用 `web.frames.cancel` 清理。

配对文件只供本机使用。浏览器通过回环地址连接 RevMCP，输入只发送给已绑定且允许输入的文档。结束时扩展会抬起本次按下的键和按钮并释放 Edge 调试连接。

[Microsoft Edge 支持的扩展接口](https://learn.microsoft.com/en-us/microsoft-edge/extensions/developer-guide/api-support) · [标签页 API](https://developer.chrome.com/docs/extensions/reference/api/tabs) · [浏览器输入协议](https://chromedevtools.github.io/devtools-protocol/tot/Input/)
