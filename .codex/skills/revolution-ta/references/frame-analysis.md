# 帧调试与 Shader 溯源

**从一帧实际画面追到哪次绘制、哪个 Pass、用的什么资源。** 先确认 Game 视图里的相机和目标对象在正常绘制。用事件表找到候选，再读取该事件实际生效的混合、剔除、深度、模板、纹理和关键字。最后以 Shader 的资产位置、Pass 名和源码行号复查声明。

这条流程参考 RenderDoc 的事件浏览和管线状态查看方式，数据来自当前 Unity Editor Play 的本地 Frame Debugger。抓帧期间暂时占用回放位置，完成、失败或取消后归还帧调试器和本次修改的播放状态。 [RenderDoc 事件浏览](https://github.com/baldurk/renderdoc/blob/v1.x/docs/window/event_browser.rst) · [RenderDoc 管线状态](https://github.com/baldurk/renderdoc/blob/v1.x/docs/window/pipeline_state.rst) · [Unity 2022.3 帧事件信息](https://docs.unity3d.com/2022.3/Documentation/Manual/frame-debugger-window-event-information.html)

## 在 RevCLI 里看一帧

用项目相邻的 RevCLI。编辑器进入 Play，保持 Game 标签可绘制，并在本地 Editor 连接下抓帧。抓取需显式加 `--confirm`。查询一个动态画面时，每次调用都捕获当前的新帧。事件号只在对应帧内表示顺序。

```powershell
python Revolution.RevCLI/rev.py --project $project --mode live commands --live --query ta.
python Revolution.RevCLI/rev.py --project $project --mode live --confirm ta frame-events --set limit=32
python Revolution.RevCLI/rev.py --project $project --mode live --confirm --full ta frame-analyze --set "eventIndex=$event" --set limit=12 --set bindingLimit=16
```

选取 `ta.frame-events` 返回的 `index` 填入 `$event`。两次捕获之间画面可能变化。可同时传 `query` 核对本轮事件，条件不符时重新定位。只传 `query` 时选取包含该文本的第一条事件。它匹配事件类型、渲染阶段、关联对象名或层级路径。

事件回执的 `previewStatus` 为 `available` 时，可在同条件下请求并保存颜色目标预览。

```powershell
python Revolution.RevCLI/rev.py --project $project --mode live --confirm ta frame-analyze --set "eventIndex=$event" --set preview=true --save $png
```

预览使用所选事件实际提供的二维颜色渲染目标，等比缩到最长边 1024 像素并转为 RGBA8 PNG。渲染目标的原尺寸、格式和读写动作在 `renderTarget`。Unity 仅提供背缓冲描述、深度目标或没有可读颜色纹理时，`previewReason` 给出本轮原因。

## 在 RevMCP 里取回实测和源码

先用 `rev_bind` 绑定 Unity 工程，再用 `rev_discover(target: "editor", query: "ta.")` 找实时接口。在 `rev_call` 中选择 `target: "editor"`、`action: "ta.frame-analyze"`，传 `confirm: true`。可用 `arguments: {"eventIndex": 12, "preview": true, "limit": 8, "bindingLimit": 12}`。例子里的 12 要换成当前事件号；需要完整绑定值时设 `full: true`。预览可用时，回复包含真实 PNG 和同一份结构化数据。

| 回执 | 怎么读 |
| --- | --- |
| `frame`、`frameHash`、`selected` | 对照同一轮的阶段、对象、顺序号与整帧统计。一次事件可能包含多笔绘制。 |
| `renderTarget`、`geometry` | 查看颜色目标尺寸和格式、是否背缓冲，以及几何、索引和实例数量。 |
| `blend`、`raster`、`depth`、`stencil` | 查看该事件实际的混合、写掩码、剔除、深度和模板状态。 |
| `shader`、`bindings` | 用实际 Shader、Pass、LightMode 和关键字核对纹理及数值。每类绑定另有 `total` 和 `truncated`，`bindingLimit` 上限为 64。 |
| `source` | `frameInstance` 表示从实测 Shader 实例定位资产。`hintNameMatch` 或 `nameMatch` 表示按同名源码建立候选。Pass 无法唯一对照时查 `passStatus`，再核对下标、名字与标签。 |

AssetBundle 中的 Shader 没有项目资产路径时，可给帧分析传 `source` 指向工程内同名 Shader 或材质。回执会核对名字并标明匹配方式。独立查代码可走 `ta.shader-source`，用 `passIndex` 或 `line` 定位，查看 `selectedPass`、`directives`、`renderStateDeclarations` 与带行号的片段。这里返回的是 ShaderLab 声明，`#include` 和 `UsePass` 会保留引用目标，可沿路径打开后续代码。

```powershell
python Revolution.RevCLI/rev.py --project $project --mode live --full ta shader-source --set 'source="Assets/GameShader/YayaMemories/YayaBookPaper.shader"' --set passIndex=0 --set lines=30
```

例如排查透明边缘时，先确认所选绘制确实使用目标 Pass，核对 `blend`、`depth.write` 和绑定的透明度纹理，再检查源码所声明的 Blend、ZWrite 和输出 Alpha。调整后用原机位重拍。GPU 时间另用 `ta.profile` 或目标平台整帧采样，取证抓帧和 GPU 计时走各自的窗口。
