# ShowTime 的真实 Play 自动化

首先启动目标项目自己的 Play 场景，发现注册状态。框架仓库的 `Assets/Scenes/SampleScene.unity` 带代码生成的演示。进入 Play 后先调用 `演出/演示 2d`、`演出/演示 3d` 或 `演出/演示 studio`，这些命令会装配真正的播放器，然后才有 `showtime.*`。

| 用户 GM 指令 | 入参 | 用于核对 |
| --- | --- | --- |
| `演出/查询` | 无 | 演出名称、当前阶段、秒数、循环次数、事件数和错误 |
| `演出/暂停` / `演出/继续` | 无 | 暂停状态与从同一时刻继续 |
| `演出/定位 Idle 0.5` | 阶段与局部秒数 | 定点构图，不执行过去的声音 |
| `演出/推进 1` | 秒数 | 手动时钟真实跨段，不建议在自动时钟使用 |
| `演出/退场` / `演出/停止` | 无 | 逐段退场或立即归还场景 |
| `演出/演示 2d` / `演出/演示 3d` | 维度 | 仓库样板场景内创建完整舞台 |
| `演出/换演员` / `演出/无效绑定` | 无 | 在样板验证热换与无效输入保护 |
| `演出/自检` / `演出/清理演示` | 无 | 双实例、事件边界，再关闭当前测试舞台 |
| `演出/轨道自检` | 无 | 检查真实淡入、材质参数、种子粒子和域关闭回收。编辑器另检查 Animator 采样及复位 |

启动运行时桥后，RevCLI 可直接用 `showtime state` 和 `showtime seek Idle 0.5`。MCP 用 `game / showtime.state {}`，控制用 `game / showtime.control {"operation":"seek","phase":"Idle","seconds":0.5}`。两个入口调用相同的 Unity 方法。

```powershell
python scripts/showtime_plan.py 2d | python <Revolution.RevMCP>/rev_mcp.py --project "<Unity工程>" run -
```

演示运行一次后再提交计划，MCP 才能验证全部动作已注册。计划读取实际镜头数值、演出快照、视角和上一个演员复位结果。结束后清理自己创建的舞台；开始前记住原场景及 Play 状态。加 `--capture` 会用编辑器 Play 中真正的出图 Camera 取两张画面。非示例项目沿同样的可观察状态选择自己的准备、真实动作和清理。

## 🎬 ShowTime 0.2.0 单包展台

框架仓库在 SampleScene 进入 Play 后开启 `runtime start`，再执行 `python rev.py --project <工程> game gm "演出/演示" studio`。自有项目在开发态使用 `RevShowTimeAutomation.AttachStage(player, portrait, lighting, history)` 登记实际持有的对象。只需预览时可单独传 `portrait: preview`。一次只开放一套工具，切换前释放旧登记。每条命令均可在最后追加 `--session <目录>` 指向开发版 Player。

```powershell
python rev.py --project $project showtime advance 2.25
python rev.py --project $project showtime portrait yaw 30
python rev.py --project $project showtime light blend 0.5
python rev.py --project $project showtime history state
python rev.py --project $project game gm "演出/清理演示"
```

### 🕹️ 单一 ShowTime 命令入口

| RevCLI 在 `showtime` 后的参数 | 运行时动作 | GM 完整命令 | 观察结果 |
| --- | --- | --- | --- |
| `state` | `showtime.state` | `演出/查询` | 查看阶段、秒数、`forwardOnly`、`frames` 与 `cues` |
| `refresh` | `showtime.control`，操作 `refresh` | `演出/重采` | 重采当前阶段前向轨，秒数和通知数保持 |
| `portrait state` | `showtime.portrait.state` | `演出/卡片查询` | 输出尺寸、角度、连接和拖动状态 |
| `portrait yaw -30` | `showtime.portrait.yaw`，`degrees` | `演出/卡片转向 -30` | 相对原始姿势的角度，传零回正 |
| `portrait resize 512 512` | `showtime.portrait.resize`，`width`、`height` | `演出/卡片尺寸 512 512` | 各边 1 至 4096 像素，受设备上限约束 |
| `light state` | `showtime.light.state` | `演出/布光查询` | 三盏灯的实际强度与开关状态 |
| `light blend 0.5` | `showtime.light.blend`，`mix` | `演出/布光混合 0.5` | 在两端配方间混合，比例 0 至 1 |
| `light restore` | `showtime.light.restore` | `演出/布光还原` | 回到借用前的灯位，比例为 -1 |
| `history state` | `showtime.history.state` | `演出/历史查询` | 提交次数、读写状态与最近拒读原因 |
| `history reset` | `showtime.history.reset` | `演出/历史重置` | 在两帧之间清空读取资格，未归还时拒绝 |
| `game gm "演出/展台自检"`（直接接在全局参数后） | 样板场景 GM | `演出/展台自检` | 开发态使用隔离对象，成功返回 `stage restored` |

RevMCP 会在第一步之前预检整份计划。先运行同名样板并重新发现动作，确保工作室的卡片、灯光和历史已登记。样板可使用 `python Skills/revolution-showtime/scripts/showtime_plan.py studio` 生成 RevMCP 计划，按授权选择是否执行。`--capture` 在工作室模式使用游戏截图。业务项目替换示例 GM。清理后只关闭本次开启的运行服务和 Play。前向轨拒绝跳秒和继承已有进度，重拍从起点使用相同时钟推进。完整接线见[演出系统](https://github.com/Yokino337088/Revolution/wiki/演出系统)。
