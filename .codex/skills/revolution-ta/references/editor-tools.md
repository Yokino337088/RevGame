# 技术美术工作台与自动化

## 先决定要哪一层的证据

1. 检查项目中已导入的 Shader 或材质。用 `ta.inspect` 看 Pass 编号、当前设备是否支持、启用关键字和 Shader 编译消息。材质属性的实际值可用 `material.inspect`，场景或 UGUI 实际绑定用 `render.inspect`。
2. 先 `ta.render` 确认画面。传 `source`、`pass`、`width`、`height`。可以用 `inputTexture` 替换 `textureProperty`（默认 `_MainTex`），用 `timeProperty` 和 `time` 固定动效时间。返回图和真实尺寸。RevMCP 直接返回 PNG，RevCLI 的 `ta render --save` 可保存原图，临时图由工具读取后回收。
3. 烘成正式纹理时走 `ta.bake`。输入一份工程内 Shader 或材质，输出为 `Assets/…/*.png`。获得写入授权后传 `confirm: true`（CLI 为 `--confirm`），仅覆盖指定旧文件时才设 `overwrite: true`。验文件、贴图尺寸和导入设置。工具默认 Clamp、Bilinear、关闭 Mip 和 CPU 读写，输出未压缩 RGBA32；随后根据项目平台与包体预算选择实际压缩。
4. 进入在线 Unity 的 Editor Play 并显示 Game 视图后，先用 `ta.frame-events` 浏览实际帧事件，再用 `ta.frame-analyze` 在一份回执中取得选中事件的绑定、Shader 源码和可选的颜色目标预览。两项抓帧都传 `confirm: true`。每次调用抓当前一帧，连续对拍先固定画面。 [帧调试与 Shader 溯源](frame-analysis.md)
5. `ta.profile` 用 Windows x64 DX11 编辑器的实际 GPU 时间戳计量同一个离屏 Pass 或 A/B。固定尺寸、时间、贴图和绘制次数。A 与 B 可以是同一资产不同 Pass。必须核对 `available: true`、两路 `samples`、P50/P95、设备和 API。范围是一次绘制批次，场内整帧按目标平台另测。其它图形 API 回执会解释计时不可用。

## 输入与图集

`source` 接收 `Assets/` 或 `Packages/` 下已导入的材质或 Shader 路径。选择 Shader 时用默认材质值。先保证单个 Pass 可在 UV 平面渲染，按需要把最终颜色或打包后的数据接出来。场景灯、屏幕颜色、阴影、多 Pass 依赖应在场景镜头验证。Compute Shader、HDR 纹理和要跨 Pass 传递的结果需要使用对应的制作流程。

静态图为 `frames=1`。循环图集的 `frames` 为 2–64，另填暴露的 Float/Range 属性（如 `_BakeTime`）、首帧 `time`、`duration`、`columns` 和 `padding`。采样间隔为循环秒数除以帧数，最后不重复第一帧。格子从 Unity UV 左下角按行排，四边复制最近像素。图集默认按颜色导入。存权重、坡度和编码数据时设置 `linear: true`，编码约定由源 Pass 和运行时读取方共同决定。

## 人工与 AI 走同一个入口

窗口在 `Revolution.Tools/技术美术/Shader 烘焙`。用 Project 中选中的 Shader 或材质打开可自动带入素材。离屏操作用带图形设备的 Unity。发现动作后确认实际项目和版本。

```powershell
python Revolution.RevCLI/rev.py --project $project --mode live commands --query ta.
python Revolution.RevCLI/rev.py --project $project --mode live ta render --set 'source="Assets/Art/Fog.mat"' --set width=320 --set height=180 --save fog-preview.png
python Revolution.RevCLI/rev.py --project $project --mode live --confirm ta bake --set 'source="Assets/Art/Fog.mat"' --set 'output="Assets/Bakes/Fog.png"'
```

MCP 先用 `rev_discover(target: "editor", query: "ta.")`，再以 `target: "editor"` 调用真实动作。帧事件和 GPU 计时会跨编辑帧等待，串行执行，计划在 `finally` 归还自己创建的测试文件或场景。用户请求的正式烘焙结果由项目持有。

[Revolution 技术美术能力](https://github.com/Yokino337088/Revolution/wiki/技术美术能力) · [Unity Frame Debugger](https://docs.unity3d.com/2022.3/Documentation/Manual/FrameDebugger.html) · [D3D11 GPU 时间戳](https://learn.microsoft.com/en-us/windows/win32/api/d3d11/ne-d3d11-d3d11_query)

## 分离绘制的图像验收

Windows DX11 的 `RevGpuBatchTimer.CompileTrial` 只在编辑器根据项目已导入的 Shader 创建内存变体，使用者负责清理变体、材质、纹理和计时查询。固定相位先测未分层参考，保留原色彩空间、混合、相机和网格。检查缓存分辨率、通道精度、透明边界和旋转角舍入误差。重复绘制折算的时间不能冒充整帧收益。复现步骤见[分层对照](../../revolution-performance/references/frame-budget.md#剑刃缓存与能量场分层对照)。

## 剑气长时间旋转

沿用[分层场景和诊断参数](../../revolution-performance/references/frame-budget.md#逐刃独立方向与长相位验收)。共享一个旋转坐标会丢失大时间值下各方向的舍入差异。先用原纹素中心独立取 Alpha，逐刃沿用原角度，再测额外缓存、边界判断和混合贡献。固定时钟只说明该相位，不等同于持续运行。检查丢失渲染目标后是否恢复原材质、回池时是否释放独占资源，确认同版目标平台 AB 含本次 Shader。

## 真实交火的相机与图层计时

编辑器在内置前向主相机上用 RevGpuBatchTimer.ObserveCamera 从 BeforeForwardOpaque 到 AfterEverything 计时，下一帧读回或取消时解除事件。分组仅是离屏逐个重绘的估计，不能相加或等同于引擎实际合批。记录渲染器数量、引擎调用数、有效样本和缺测，带探针数据不能用作正常帧率。

## 透明绘制的连续分段与复用

用 `RevOrderedDraw` 做编辑器保序离屏实验，先明确排序层、顺序、队列、深度和同分来源，再按相邻材质、图集页和参数区域合并。跨无关渲染器调用 Break。先 Upload 再 Draw，等 GPU 返回后才 Begin，退出 Dispose。相同排序键不能据此认定实机透明顺序相同。

## 三层弹道同帧合批对照

在隔离交火帧读取实际 Sprite 变换、图集页、UV 和分层材质。线性项目按原顶点色转换后用 Color32 量化。跨外部图层断开。原绘制和候选交替先后，只有两次计时均完成才计样。核对像素与组装时间，未达标只保留实验。

## 战斗数字与描边同帧对照

按原字距、锚点、字号、变换与透明度生成每个字形四角，正文和四个方向描边同时保留。口号单列，同批只复用同字体、字号、内容、间距与颜色的相邻结果。跨帧丢弃，缺字整批拒绝。读回核对覆盖、最大通道差和差值超过三级的数量。当前仅用于编辑器实验。

## 弹道静态几何缓存

按 Sprite 和图集版本复用局部四角、纹理页和 UV，逐帧读取颜色、矩阵、材质和排序。RevOrderedDraw.ReuseGeometry 只在有效顶点数相同且 UV 完整一致时跳过静态上传。断开、缩容、换页及回池必须验证。分开报告局部模板命中、实际省去的上传段和原图重绘时间。

## 伤害数字正文和四向描边预烘焙

仅编辑器用 CreateGlyphMask 生成字形遮罩。正文和四个描边分层缓存，保留透明顺序，字体重建时失效。分开记录首次烘焙与绘制，核对缺字、图集内存和逐像素误差。两场绘制均变慢且边缘有差异，禁止默认启用。
