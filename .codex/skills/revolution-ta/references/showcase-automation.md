# 展示工具的生成与验收

## 选择项目和输入

`scripts/showcase.py` 从可编辑 JSON 开始，调用已安装的 Revolution 工具和 Unity 模板。Python 3.10+。示例命令从技能目录运行。工作目录是 Unity 或项目根时，用技能目录下脚本的绝对路径。所有命令使用显式工程路径。空的角色路径使用固定的几何观测员作为构图样件，工具也支持项目自己的角色 Prefab、动画片段和配乐。雨、雾、湿地或造型变化由场景、材质和角色资产提供。新增角色资产的 DCC 制作、定制渲染管线接线和正式工程的目录归属按项目处理。

| 命令 | 输入 | 结果 |
| --- | --- | --- |
| `init` | 输出 JSON，可选 `--id` 和 `--title` | 一个完整可编辑的分镜方案 |
| `validate` | 方案，可选 `--project` | 验证连续镜头、切镜、数值和可选资产路径 |
| `install` | Unity 工程 | 安装 C#、Shader 和程序集模板，可重复运行 |
| `build` | 方案、工程和 RevCLI | 通过实际注册的 `ta.showcase.build` 输出独立场景与材质 |
| `accept` | 方案、当前专用 Play、RevMCP 和新输出目录 | 实际执行 GM、检查状态、保存 PNG 与帧回执 |
| `compare` | 帧配对 JSON、RevCLI | 检查同时间、同尺寸，输出像素差和渲染上下文 |

安装目的路径为 `Assets/RevTAShowcase`，脚本发现模板已有项目修改会保留原文件。生成时默认以方案 ID 创建新目录。要把场景放在项目规定的位置，传 `--parent Assets/实际目录`。生成器会恢复之前的活动场景。迭代条件不同的方案用新的 ID，方便查看差异。生成正式材质时不会重写输入 Prefab。

## 从方案生成场景

开工确认目标工作区与用户保留的编辑态。已打开的项目走 `--mode live`，先使用已保存的场景。已关闭的独立验证工程可选 `--mode batch`，从新建的空工程启动时也能生成场景。图形验证要有真实图形设备。模板调用安装版框架中的 Editor 动作契约、RevGM、RevShader 与 RevRuntimeAutomation。`build` 回执包含 `data.scene`，后续用该值打开场景。

```powershell
python scripts/showcase.py init --out "<工作目录>/recipe.json"
python scripts/showcase.py validate "<工作目录>/recipe.json" --project "<Unity工程>"
python scripts/showcase.py install --project "<Unity工程>"
python scripts/showcase.py build "<工作目录>/recipe.json" --project "<Unity工程>" --cli "<RevCLI>/rev.py"
```

模板包括方向光组、可替换角色、舞台、相机硬切与平滑插值、角色动作时间、原生粒子和 `RevShader` 控制的发光强度。音源可选，设置时在同一 DSP 时间调度音效和播放。待机转台暴露 `TryOrbit`。旧 Input Manager 启用时，样例场景的鼠标左键与单指拖动调用这个入口。接入新输入系统或产品 UI 时，用项目的指针事件调用 `TryOrbit`。模板的工具场景一次启用一个展示宿主。

## 验收已打开的专用 Play

用 RevCLI 检查初始场景、编辑态和未保存内容。保存初始场景列表。可在一个独立测试工程中打开生成回执中的场景，通过项目既有的 Editor Play 或启动流程进入 Play 并开启运行时桥。在工具里先发现 `ta.showcase.state`、`ta.showcase.capture` 和实际注册的 GM。回执中的展示 ID 必须与方案一致。

```powershell
python "<RevCLI>/rev.py" --project "<Unity工程>" --mode live editor status
python "<RevCLI>/rev.py" --project "<Unity工程>" --mode live scene list
python "<RevCLI>/rev.py" --project "<Unity工程>" --mode live editor play --set 'scene="Assets/RevTAShowcase/lantern-observatory/Showcase.unity"'
python "<RevCLI>/rev.py" --project "<Unity工程>" --mode live runtime start
python scripts/showcase.py accept "<工作目录>/recipe.json" --project "<Unity工程>" --mcp "<RevMCP>/rev_mcp.py" --out "<新的证据目录>"
```

已明确绑定独立开发会话时可加 `--runtime-endpoint <runtime.json>`。该文件由本机工具管理。不要在项目外输出、转发凭据。主要选择点都由同一动作入口执行，验收完成的 `finally` 会恢复自动播放。结束本轮自行开启的 Play，恢复开始时的场景。已存在的用户会话和修改按项目规则保留。

| GM 完整命令和示例 | 参数 | 实际后置断言 |
| --- | --- | --- |
| `TA/展示采样 54` | 演出帧号，整数，范围 `0..durationFrames-1` | 保持该帧，返回 `frame 54` |
| `TA/展示验收 54` | 当前应已取样的帧号 | 已取样、相机有效、Shader 参数与该镜头一致，返回 `ready 54` |
| `TA/展示转动 30` | 相对转台角度，单位度 | 待机角色转动，镜头位置保持，返回 `orbit` |
| `TA/展示重播` | 无 | 恢复正常播放并归零转台，返回 `replayed` |

`accept` 保存取样的实际 Play 相机画面，也会执行越界请求、检查状态保持、核对 Unity 错误数。默认方案的 0、54、135 帧分别覆盖建立场景、揭示和待机。应保留首次有效帧，切镜另查相邻帧。相机抓帧使用真实图形设备和 `Camera.Render`。定制管线根据它自己的接口处理手动渲染。若需验收叠在游戏画面上的 UI，使用 `runtime.screenshot` 取 Game View。该操作与相机图分别记录来源。

## 复刻或版本回归的帧对照

配对文件为 JSON 数组。每项含 `label`、`reference`、`candidate`，后两者为各自的 JSON 回执路径。回执应包含 PNG 路径、宽高和演出秒数 `time`，或由 `accept` 生成的 `showcase.frame` 和 `showcase.fps`。相对路径按提供该字段的文件目录解析。可用 `toleranceSeconds` 指定计时容差，默认 .001 秒。可选 `rect` 是 PNG 左上原点的 `[x, y, width, height]`，`maxMae` 是项目认可的 RGB 平均绝对差，满量程 255。

```powershell
python scripts/showcase.py compare "<证据目录>/pairs.json" --cli "<RevCLI>/rev.py" --out "<证据目录>/comparison.json"
```

先复核相机、分辨率、图形 API、管线和曝光。输出会保留两边运行上下文。再用局部视觉对比检查残差。阈值由任务或项目验收输入决定。可以先对同一个样点重复取帧，核对采样稳定，再比较两个版本。粒子、TAA 和自动曝光可能随历史变化，留真实种子、预热条件与取样顺序。

## 资产与场景接管

以 [原始方案](../assets/showcase/recipe.json) 的字段为准，`validate` 会拒绝拼写错误或未知字段。`purpose` 是给制作与验收使用的设计意图。用 `lookHeight` 设置舞台中轴线上的关注高度，换关注点时以项目镜头轨或挂点实现。`accent` 控制粒子发光强度，实体的发光窗或面罩由对应材质实现。

方案的 `fps`、`durationFrames`、`idleStartFrame` 集中管理区间。镜头按 `[start,end)` 连续覆盖全段，待机从明确切镜处循环。扩展武器、服装、粒子与声音时在方案列出具体开发阶段和所有者。将外部美术绑定到已有骨骼和挂点，确认场景切换后的释放。材质模板优先使用项目实际管线与 Shader Pass。使用 Shader 动效图集、屏幕特效和更复杂的镜头/声轨时，从下面入口扩展。

- [Shader 与材质制作](shader-and-material.md)
- [技术美术工作台](editor-tools.md)
- [Shader 动效图集烘焙](shader-motion-baking.md)
- [外观校准与光照烘焙](lookdev-and-baking.md)
