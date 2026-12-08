# RevGame 网页版交付

## GitHub Actions 出包

- WebGL 测试包和正式包由用户从已推送的 `main` 手动触发，分别进入 [WebGL 测试包入口](../../../../.github/workflows/revgame-gameci-test-webgl.yml) 和 [WebGL 正式包入口](../../../../.github/workflows/revgame-gameci-personal-webgl.yml)。“围棋大作战test”测试包启用自动化宏和帧时采样，“围棋大作战”正式包使用正式配置。两者都使用 IL2CPP 及选定提交的 `Assets/StreamingAssets/WebGL`。
- 测试包按普通网址打开可走玩家入口，需要隔离测试时可加 `?revAutomation=1`。正式 Pages 从 `/RevGame/` 按普通玩家方式进入，已授权的 Edge 用 `web.tab.bind` 可在同一个地址启动隔离会话。测试只在当前 Unity 实例的内存文件系统里写存档。历史 `/automation/` 链接继续用于兼容原有用例。 [框架 WebGL 测试桥](../../revolution-framework/references/webgl-delivery.md)
- Actions 上传包内的 `rev-build.json` 与 `RevGame/` 网页目录。通过静态 HTTP 服务打开 `RevGame/index.html`，Brotli 文件按实际文件类型及 `Content-Encoding` 配置。两种包并行试跑时使用不同来源地址，按地址隔离浏览器存档。
- 正式包验包并上传成品后，同一条工作流自动更新 GitHub Pages 试玩站。测试包留在 Actions 的 Artifacts 中供内测。核对 Build ID、目标资源摘要和浏览器实际画面。 [GameCI 出包](gameci-build-delivery.md)

## 本机 Player 工具链排查

常规开发在验收通过并确认推送成功后结束。下列 WebGL Player 构建步骤用于用户本轮明确委托的本机排查，需要使用云端 WebGL AB 时按目标版本核对回写。 [最高交付规范](../../../../AGENTS.md#最高交付规范) · [三端资源包回写](gameci-build-delivery.md#gameres-推送后自动补齐三端-ab)

1. 用工程相邻的 `Revolution.RevCLI/rev.py`，显式指定 `RevGame_Client/UnityProject/RevGame.Unity` 的绝对路径。查 `editor status`、`build targets` 与 `build settings`，记下开始的目标。切到 WebGL 后等编辑器稳定。
   切平台的内存工单在域重载后若回读 `JobNotFound`，先查实际活动目标和编译状态。目标已正确时继续原流程。
2. 使用对应回写提交中的 WebGL AB，核对 `Assets/StreamingAssets/WebGL/WebGL`、`BuildManifest.json`、映射与文件摘要。
3. 确需排查本机 Player 工具链时，用 `build player --target WebGL --backend il2cpp --path <暂存目录>/Web --detach` 生成内部验证包。记录工单 ID 后跟踪 `job <id> --wait`。客户端超时后查询原工单与产物旁的 `rev-build.json`。中文 Windows 上若 Emscripten 日志先报 GBK 解码错误，核对框架的 `PYTHONUTF8` 补丁和运行 Editor 的实际进程环境。内存工单若报 `target-started` 路径缺失，查已安装框架版本。见 [Revolution WebGL 参考](../../revolution-framework/references/webgl-delivery.md)。
4. 在暂存区核对产物与项目依赖，再按任务需要交接。2026-11-21 的原包同时复制了 PC 和 Android 资源，最终交付只取 WebGL 资源。发布文件与源包按清单和摘要核验。构建结束后恢复动手前记录的活动目标，以 `build settings` 回读为准。

## 网页入口、全屏和声音

- 本机从交付目录的 `启动网页游戏.cmd` 启动。它拉起只监听回环地址的 `WebPreview.ps1`，并打开 `http://127.0.0.1:17890/`。直接双击 HTML 时，模板在 Unity 下载前给出启动提示。线上部署把整个交付目录一起上传，按 [Unity 2022.3 WebGL 部署](https://docs.unity3d.com/2022.3/Documentation/Manual/webgl-deploying.html) 核对 Brotli 响应头和 Wasm MIME。
- 模板为 `Assets/WebGLTemplates/RevGameFullscreen/index.html`。公开链接直接启动《围棋大作战》，本机和公开版都使用普通浏览器窗口。画布铺满当前视口，只由玩家点击「全屏」请求原生全屏。沿 [Fullscreen 标准](https://fullscreen.spec.whatwg.org/#dom-element-requestfullscreen) 核对退出和拒绝后的行为。
- 浏览器验收启用时，从序章或大厅按真实入口走完输入、BGM、操作音和战斗。Unity 2022.3 的 `PrintScreen` 键位由框架映射到 `KeyCode.Print`。音频先看真实用户交互后的播放状态，再查 AB 导入。避免只凭 Console 没有错误判断有声。存档跨刷新验证需要同一地址与页面目录。

## 正式包内容

- 六章、解锁棋子、篇章回放、奖励和鸦鸦小屋采用 `Consts.WebContentOpenByDefault` 的 Web Player 策略。正常入口用 `GameFlow.ReplayOpeningStory` 和 `ReplayTutorial`，开发专用宏只保护诊断注册和预览控制。
- 内容可访问、序章与教学重看、实际通关与领取状态分别核对。持续使用真实通关记录和奖励条件。浏览器原生全屏与 Unity Player 运行状态分别记录。
- 证据按本次范围记录。构建、HTTP 预检、编译通过和实际浏览器对局各有自己的结论。历史实测、工单和定位过程见 [WebGL 构建踩坑复盘](../../../../RevGame_Client/文档/安卓构建踩坑报告/WebGL构建踩坑复盘_2026-11-21.html)。

## GitHub Pages 发布

- 发布仓库为 `Yokino337088/RevGame`，公开入口为 [GitHub Pages](https://yokino337088.github.io/RevGame/)。`main` 维护 README 入口、Unity 模板和转换脚本。Pages 发布来源为 `gh-pages` 根目录。
- 用户在 `main` 上手动启动 WebGL 正式包或全平台总出包。单平台验包后发布网页，全平台公开 Release 后发布网页。两个入口使用同一个「发布到 GitHub Pages」任务，从同一次运行取 WebGL 正式成品，全量替换 `gh-pages` 上的网页入口、`Build/`、模板和 `StreamingAssets/`。任务推送分支后显式请求 Pages 构建，等对应提交上线，再比对试玩网址返回的首页与本版资源清单。运行摘要给出试玩网址、源码提交、Build ID 和网页分支提交。 [WebGL 正式包入口](../../../../.github/workflows/revgame-gameci-personal-webgl.yml) · [全平台总出包](../../../../.github/workflows/revgame-bundle-release.yml) · [Pages 构建接口](https://docs.github.com/en/rest/pages/pages#request-a-github-pages-build)
- 站点推送前，「Chromium 首屏检查（观察）」另取本轮正式成品，转换后从回环地址的 `/RevGame/` 启动。浏览器核对 Loader、框架脚本、数据、Wasm、首屏预载 AB 和大厅资源，再等画布绘出游戏画面。任务摘要记录成败，画面附件保留 3 天。观察期结束前，浏览器告警随流水线提供证据，发布任务按自身的成品与站点校验判定。 [浏览器检查脚本](../../../../tools/WebGLPreview/smoke-github-pages.mjs)
- 在当前 Edge 使用 [Revolution Edge 扩展](../../../../tools/Revolution.Edge/README.md) 和项目 RevMCP 的 `--runtime-endpoint <固定目录>/runtime.json edge-bridge`。同一设备配对一次并保存站点许可。用 [正式试玩地址](https://yokino337088.github.io/RevGame/) 绑定原标签，或在同一个窗口开 `active: false` 的测试标签。先用 `rev_discover` 核对页面实际注册，再用 `game.snapshot` 断言推进和业务结果。后台标签不切换前台，实际帧率采样只在有可见绘制时单独运行。
- 正式网页需要测性能时，先用已获准的 `web.tab.bind` 启动隔离文档，通过 `game.snapshot` 核对 `isolated=true`。实际玩法就绪后让画布保持可见，用 `runtime.frame-budget.begin/state/cancel` 读远征和无尽逻辑、渲染准备、等待与覆盖率。另一次窗口用 `web.frames.start/stop/cancel` 读实际绘制间隔，可选 `countTextures` 和 `measureGpu`。GPU 计时依赖浏览器扩展支持，驱动缺测保留 `null`。若 Edge 扩展尚未更新，原有 CPU 帧归因和浏览器帧间隔仍可按原入口调用。发布前的 Chromium 观测分别核对普通文档和隔离文档，再执行一次正式包短窗采样。 [操作与读数](../../revolution-performance/references/frame-budget.md)
- 需要在同一份计划自动开页和回收时，先在 Edge 授权测试站点，使用 `web.tab.open` 和 `web.tab.bind`。参数 `waitFor: "revolution"` 等待画布的实际测试桥；绑定后 RevMCP 重新发现该文档的 GM。把 `web.tab.close` 放在 `finally`，通过开页步骤的 `tabId` 回收本轮新建的页面。 [标签页自动化示例](../../../../tools/Revolution.Edge/README.md#自动打开和管理标签页)

```powershell
$endpoint = Join-Path $env:TEMP 'RevGameEdge/runtime.json'
py -3 RevGame_Client/UnityProject/Revolution.RevMCP/rev_mcp.py --runtime-endpoint $endpoint edge-bridge
```
- 发布前核对试玩网址仍为 `https://yokino337088.github.io/RevGame/`。Unity WebGL 根据网页所在目录选择 `Application.persistentDataPath`，游戏进度和设置由同一浏览器配置下的 IndexedDB 保管。更新网页产物时沿用网址和存档键，验收时从旧版保存数据，再用同一浏览器配置与网址打开新版。涉及游戏存档格式的改动还需验旧档读入。 [Unity 持久化路径](https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Application-persistentDataPath.html)
- 正式成品已上传而发布任务失败时，先按失败步骤查分支推送、Pages 构建或公网回读。产物仍在保留期内且站点尚未发布更新一轮时，可以在这条运行记录中选择 **Re-run failed jobs**。两条入口共用网页发布队列，按运行的原始触发时间拒绝过时的发布。同一运行重试且网页文件相同时，复用该运行已有的分支提交。确认线上校验通过后再交接。 [Wiki 发布步骤](https://github.com/Yokino337088/RevGame/wiki/%E6%9E%84%E5%BB%BA-GitHubPages%E9%83%A8%E7%BD%B2WebGL#auto-publish)
- 需要手动整理成品时，运行 `node tools/WebGLPreview/prepare-github-pages.mjs <Web 源目录> <新的暂存目录>`。附带的 WebGL AB 先校验内容再按摘要落到 `StreamingAssets/<版号>/WebGL`。入口使用同一版本目录，Unity 对这部分内容采用 `immutable` 缓存。初次进入一版时低优先级预下载 7 个必要包，分批预热使用已有交接和资源租约。用相同网络条件核对首屏请求是否与引擎启动重叠，分别量冷启动和 HTTP 缓存清理后的 AB 传输量。 [GitHub Pages 部署实战](../../../../RevGame_Client/文档/安卓构建踩坑报告/GitHubPages部署WebGL实战指南_2026-11-21.html)
- 手动上传中断时回读远端引用。经代理的 Git HTTP 上传无法收尾时，使用发布指南中对当前命令生效的参数重试同一提交。按同样方法核对公开地址返回的首页和本版资源文件。

## 决斗内核与退出

- `RevGame_Client/RevGameCore/BuildWebGL.py` 使用当前 Unity 的 Windows WebGL 工具链，从同一 C++17 真源产出 `Assets/Plugins/RevGameCore/WebGL/libRevGameCore.a`，用 Node 执行内核现有 FIFO 与检查点测试。WebGL 的 `DuelCorePipe` 经 `__Internal` 解析六个 `GameCore_*` 符号。Editor、桌面与服务端仍各取自己的库。核对归档、IL2CPP 跨语言调用与真实对局入口。
- 大厅的「我不玩了」沿 `GameFlow.RequestQuit`。先提交待保存的设置和积分。模板通过当前实例的 `Quit()` 收尾，再由 `RevGameBrowser.jslib` 等待已有的文件同步，并把最后的存档写入浏览器 IndexedDB。确认写入后才关页或显示「已保存并退出游戏」。同步失败时保留重试入口。按同一来源和目录验证旧档、设置、无尽续档与退出后重新进入。
- 编译命令、跨语言接口和退出链详见 [WebGL 原生插件与 P/Invoke 复盘](../../../../RevGame_Client/文档/安卓构建踩坑报告/WebGL原生插件与PInvoke踩坑复盘_2026-11-21.html)。

## 网页 Agent Key

- `PvpAgentSettingsPanel` 在 Unity 输入框对应位置提供原生 HTML 密码框。打开时暂时交还全页键盘，关页或退域时移除 DOM 控件并恢复 Unity 键盘捕获。用实际粘贴事件验证，输入仅在授权时跨 Wasm 边界进入业务。
- 网页授权归常驻 `PvpService` 内存持有，清除 Key 或载入新页面便关闭云端。浏览器缓存用于资源，Key 只提交给配置的 DeepSeek 接口。用假 Key 验证保存、重开面板、清除和刷新，支付型真实调用留给玩家自己的授权。必要时用无凭据 OPTIONS 核对当前站点的 CORS。
