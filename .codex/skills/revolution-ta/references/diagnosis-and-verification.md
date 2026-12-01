# 诊断与画面验收

先用现有场景复现，最少记下 Unity 版本、管线和质量档、Build Target、Editor 或设备图形 API、资源模式、主包来源、场景与触发步骤。保留首次错误与实拍，再选择只改一处能证伪的假设。

| 症状 | 优先区分哪两层 | 用什么证据 |
|---|---|---|
| 粉屏、材质 Shader 不支持 | 源 Shader 或 Pass 无法在目标环境编译，或包来源与当前环境不符 | 查真实 Shader 名、`shader.isSupported`、编译错误、实际 Pass、目标 API 与主包名称。直读和 AB 做同条件对照，检查 Shader 变体与共享包依赖 |
| 白图、UI 按钮只有底色 | 引用缺失，或 Sprite 有引用但图集像素未绑定 | 查 Sprite GUID 和名字、`packed`、`sprite.texture`、`Image.mainTexture`、Atlas 标签与订阅时序。查看首帧后的真实像素 |
| 串图、边缘黑白线、帧乱或倒置 | 纹理或 Atlas 矩形错，或混合、翻转、留边和导入与采样约定不一致 | 查材质纹理、Sprite `rect` 与 `textureRect`、旋转和紧密打包，核对 `_SpriteUV`、`_FrameUV` 等具体键及 C# 写入。黑白背景对照 |
| UI 过遮罩、层级错误或透明叠加过亮 | uGUI 的 Stencil、Clip 与 Canvas 顺序，或世界 Renderer 的队列、深度和混合 | 用 Frame Debugger 和实际遮挡场景查材质、Stencil 值、Render Queue、Sorting Layer、Order、ZTest、ZWrite 与描边或拖尾的相邻顺序 |
| 阴影、描边或景深与动画表面不贴合 | 颜色 Pass 与深度、投影或描边 Pass 的输入有差异，或相机阶段采错深度 | 固定同一姿势，分别查看颜色、深度和阴影，核对变形、裁剪和实际相机输入。 [风格化 Pass 一致性](stylized-shading.md#让所有-pass-画出同一表面) · [深度重建与屏幕边缘](camera-and-procedural-effects.md#深度重建与屏幕边缘) |
| 不同制作工具颜色不一致、亮部截断或金属变灰 | 贴图解码或打包定义，或光照、曝光与输出变换 | 用无光照通道、固定直射光、环境反射、色调映射前后的值逐层对照。 [外观校准](lookdev-and-baking.md#从美术工具校色到-unity) |
| 距离场图标发彩边，镂空缩小后变稀或遮罩断层 | 数据编码与通道，或 Mip、图集滤波和平台压缩 | 读目标纹理格式和通道，比较线性无压缩基线、实际 Mip 和目标 Player。 [距离场与纹理处理](distance-fields-and-texture-processing.md) |
| 动画网格漏帧、粒子飘离角色或到画面边缘就消失 | 顶点或帧索引、取样空间，或动态包围盒过小 | 对照已知姿势与粒子落点，固定播放进度和镜头，读实际网格、变换和 bounds。 [VAT 与蒙皮表面特效](vertex-animation-and-mesh-vfx.md) |
| 远景草木突然变密、变亮或跳变 | LOD 几何或视角图组切换，或镂空覆盖、阴影和混合 | 固定种子与相机路径，抓阈值两侧及过渡重叠期，比较可见数、轮廓、透明覆盖和 GPU 时间。 [植被与远景 LOD](vegetation-and-impostors.md) |
| 贴花投到墙背面、掠过近裁面时消失或地面与墙交界发黑 | 接收者与投影边界，或深度和法线重建 | 显示投影局部坐标、接收遮罩与法线，沿相机实际运动检查深度、盒体裁取和角度淡化。 [网格贴花与屏幕空间投影](decals-and-surface-projection.md) |
| 雾越过前景或镜头转动留下拖影 | 体积积分深度、低分辨率上采样，或历史深度与相机失配 | 对比当前帧积分、深度边缘和历史接受图，补遮挡解除和切镜后的第一帧。 [体积雾、云与重投影](volumetric-effects.md) |
| 间接绘制偶尔漏画、串实例或提交变少但整帧变慢 | 实例 ID、计数与各视图裁剪，或 Compute、深度金字塔开销 | 逐层启用裁剪，比较各阶段的可见列表、实例数和 CPU/GPU 时间，检查近平面、阴影和多相机。 [实例提交与 GPU 遮挡裁剪](gpu-driven-rendering.md) |
| 岩壁转角纹理拉伸，地表分层断裂或远处随机块跳 Mip | 投影方向、材质权重，或 UV 跳变造成的梯度错误 | 输出三轴权重、控制图与当前 Mip，慢速推拉，确认材质 ID、灰度权重及去平铺梯度。 [地表分层与三平面投影](layered-surface-materials.md) |
| 高低模烘焙后出现切线接缝、镜像法线翻向或烘到邻件 | 原图投射问题，或实际 Mesh 与烘焙的三角化、切线、Y 约定不一致 | 对照原图、平坦法线、烘焙法线和实际导入网格，用凸槽、凹槽和镜像模型逐项验证。 [高低模法线烘焙与切线](normal-map-baking.md) |
| 慢移时出现材质闪点、细线爬边，或 TAA 后短时特效拖影 | 当前帧几何与着色采样，或历史重投影与参与覆盖 | 分别看未处理颜色、法线、粗糙度、运动向量与合成帧，走开关 TAA 的同路径连拍。 [材质抗闪烁与时间抗锯齿](material-aliasing-and-taa.md) |
| 首次正常、第二次旧纹理或效果没清 | 池状态、临时材质、异步回调与资源引用 | 同条件退出再进。查 owner、属性块、事件、Tween、Mesh、RT、池和租约。等待实际完成，核对失败或晚到结果的去向 |
| 高负载掉帧、包和内存持续上升 | CPU 提交和重建、GPU 片元量、纹理或资源驻留 | 先固定负载对照，查渲染线程、GPU 时间、透明覆盖、SetPass、Batches、贴图页和资产租约。分别报告帧率、AB 磁盘字节、纹理数据量和内存 |

## 粉屏或丢失图像的检查顺序

1. 在实际渲染器上读回材质、Shader、已启用 Pass 和关键词、纹理、Sprite 图集与必要的属性值。源资源正确仍可能在运行时被旧 Prefab、自动生成器、属性块或图集绑定覆盖。
2. 确认 API、活动管线、点击进场时真正用的目标 AB 路径。Windows Editor 切到 Android Build Target 后仍运行桌面图形 API。在 RevGame Editor 真 AB 冷启动检查 PC 主包、`shared_shaders` 与对应章节包，Android Player 则检查设备上的 Android 主包和依赖。
3. 如果直读能画而 AB 失败，沿真实 `ResMap`、主包 Manifest、依赖 AssetBundle、Shader 所有者和运行时关键词组合追踪。构建前检查用于定位，实际设备或宿主第一次加载用于确认。给出明确定向的变体或缺包修复，合入原构建链。
4. 如果两种模式都不出图，依据首个 Shader 编译错误、管线标签、Pass 和图形能力定位。修复后用同一输入和平台复测。全量加入 Always Included Shaders、追加一个兜底材质或关闭画面就绪检查，都可能隐藏原本的归属或兼容问题。

## 从错误像素追到具体绘制

1. 先用 Frame Debugger 找首个改变目标像素的 draw 或 Pass，记事件、目标附件、尺寸、格式、清屏与深度状态、实际输入纹理及所属相机。跨 Pass 定位时保留最后正确与首次错误的两个中间结果。阴影按投射物、级联与过滤后的遮罩追。半透明按 [积累、透射率与合成](transparency-and-oit.md#三类-oit-的成本与验收) 追。 [作者逐 Pass 分析阴影的过程](https://github.com/candycat1992/candycat1992.github.io/blob/0641a6eba66ed12d1f254c2ae1e5b91332c744e4/_posts/2021-12-12-rdr2-shadows.md)
2. 当源码与实拍仍有矛盾时，再抓目标 API 对应的帧或编译产物。记录 Shader 名、Pass、关键词、阶段和后端，核对实际变体的纹理读取、精度或分支。先分辨编译表示再选查看器。`dxbc_reader` 处理 DXBC 文本，可辅助阅读相关抓帧数据。DXIL、SPIR-V 与其他后端沿各自工具查看。把对中间代码的推断用单一输入改动和像素对比证实。 [dxbc_reader 的输入与输出示例](https://github.com/candycat1992/dxbc_reader/blob/7c13d0e519ccaf63ce1de858d777cba59d74d36e/README.md)

## 性能与验收样本

- 固定分辨率、场景、镜头、安全区、构图、读条状态、同一次效果的归一化进度、可见数量、战斗种子及时间域。条件可控时先做同机对照。暂停或固定时钟抓静态帧，时序类截真实连拍。截图证明画面，玩法用状态断言。
- 先从目标分辨率的透明覆盖和实际 Pass 数判断 GPU 工作。片元着色优化可缩小作用区域、复用采样、将数据场离线制备或降低过密的全屏动画，维持构图、遮挡与视觉辨识。CPU 密集时查 Canvas 重建、对象和 Mesh 或 Material 实例数、绑定与批次提交。参考 [Revolution 性能测量](../../revolution-performance/references/measurement.md)。
- 未绑定前的占位、纹理颜色与 Alpha、低帧跳过表现帧、回池进度清零、屏幕边缘、亮暗背景、切换章节、关闭重入和异步取消都按实际需求覆盖。跨端差异标明 Editor 或 Player、API、AB 和设备。复验保留失败基线与同一断言，输出首个错误和收尾状态。
- Shader 修改验目标编译和 Console。带 C# 或程序集变更按项目的最后一次编译门禁。资源变更核对 AssetDatabase 保存的 Shader、材质和纹理引用、目标 Manifest 和 AB 冷启动。正式验收走项目真实入口并保留复现用的参数、图像和阶段数据。

### RevGame 可用的观测入口

先从实时注册表发现入口和当前参数。基线有 `material.inspect`、`game.background.audit`、`game.background.check`、`story.yaya-state`、`runtime.screenshot` 和 `runtime.logs`。填写 `material.inspect` 的 `path` 为工程内的真实材质路径。用 `story.yaya-state` 核对 Shader 支持性、背景纹理和绑定，再结合实拍。性能用项目已有的 `game.perf.*`，等待本次测量真正结束。互相依赖的测试步骤用 RevMCP `rev_run` 写断言与 `finally`，按 [验收工作流](../../revolution-ai-automation/SKILL.md) 清理。
