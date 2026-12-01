# 外观校准与光照烘焙

## 从美术工具校色到 Unity

做一套可重复的对照。使用同一个模型、法线贴图、HDRI、环境朝向和镜头。场内放中灰、颜色阶梯、低粗糙和高粗糙金属球，额外用角色或道具确认实际材质。关闭未参与对照的自动曝光、Bloom 与额外调色，记录管线版本和 HDR 渲染开关。如果两个工具展现结果不同，从最早出现差异的环节查。以下步骤是基于样例的校准流程。 [Substance 侧 PBR Shader](https://github.com/candycat1992/LookdevCalibration/blob/eae84a634a5c232d9d97a948f2de44a6e01caeb3/MeetMat_Substance/custom-standard.glsl) · [Unity 侧 BRDF](https://github.com/candycat1992/LookdevCalibration/blob/eae84a634a5c232d9d97a948f2de44a6e01caeb3/MeetMat_Unity/Assets/Shaders/CustomStandardBRDF.cginc)

| 按顺序核对 | 查看和记录什么 |
|---|---|
| 1. 贴图输入 | 先用无光照输出比底色、法线和打包通道。列出颜色贴图的 sRGB 采样，数据贴图的线性采样，法线 Y 方向和切线基。约定粗糙度与光滑度的输入定义，仅在定义互补时做一次 `smoothness = 1 - roughness`，后续 BRDF 的感知粗糙度到内部粗糙度转换由所用管线负责 |
| 2. 线性光照 | 用固定直射光比漫反射和高光，再启用环境反射。逐项查 HDRI 解码、旋转、环境强度、探针与预滤波 Mip 选择。只在金属球上出现差异时优先查环境与镜面项。记录贴图通道和 HDR 参数所代表的量 |
| 3. 曝光与输出 | 先比 tone mapping 前的线性场景值，再比曝光、色调映射、调色和最终 SDR 或 HDR 输出。区分环境光强度与后处理的曝光档数。截图看到的显示编码值与线性 RT 读值分开比较 |
| 4. LUT 往返 | 先用恒等 LUT 验证轴顺序、切片布局、采样位置、插值与边缘，再换成实际曲线。写明输入范围、HDR 压缩编码、输出编码、纹理导入及采样后是否还需转换。用中性灰、饱和色、零值、高于 1 的输入和切片边界测重复 Gamma 或高光截断 |

样例将颜色修正和 ACES 曲线拟合共用于显示与 LUT 生成，LUT 生成器另有 Reinhard 编码输入、输出 sRGB 值和 EXR 导出。EXR 文件扩展名本身无法确定其中数值的编码。用当前工具链的恒等输出验证交接，项目选择既有的 tone mapper 时先查其是否已包含这一步。生成并读回 LUT 适合离线制作。若项目另做生成器，核对 dispatch 边界、恢复原 `RenderTexture.active`，并释放中间 RT 和读回纹理。 [LUT Compute](https://github.com/candycat1992/LookdevCalibration/blob/eae84a634a5c232d9d97a948f2de44a6e01caeb3/MeetMat_Unity/Assets/Shaders/GenerateCustomLUT.compute) · [共用调色曲线](https://github.com/candycat1992/LookdevCalibration/blob/eae84a634a5c232d9d97a948f2de44a6e01caeb3/MeetMat_Unity/Assets/Shaders/TonemapCommon.hlsl) · [Unity 纹理 sRGB 设置](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/TextureImporterSettings-sRGBTexture.html)

## 用参考渲染判断要烘什么

LightmapperToy 用 Houdini 几何节点里的路径追踪器与烘焙器对照，用同一场景比较非方向、主方向及球谐（SH）等表达。把这个做法用来选择项目现有光照方案和数据预算。 [LightmapperToy 模式与对照](https://github.com/candycat1992/LightmapperToy/blob/fc5a7562f3eaaa162964de159941bb9a06fa96bd/README.md) · [烘焙量与系数实现](https://github.com/candycat1992/LightmapperToy/blob/fc5a7562f3eaaa162964de159941bb9a06fa96bd/includes/MeshBaker.h)

1. 用一处软阴影、一处高对比 UV 接缝和一块法线细节搭样板。锁定相机、曝光、灯光、采样数和烘焙分辨率，保留更高采样的参考图。用平坦法线和有细节的法线分别比较，能看出方向信息能否保留法线对烘焙光的响应。
2. 先用项目已有 Lightmap、Light Probe 或背景贴图满足静态与动态使用。要增加方向图或自定义 SH 数据时，写清烘入的是光照还是最终颜色、坐标基和系数顺序、精度、贴图通道以及运行时怎样解码与叠加实时光。核对底色有没有参与两次。Unity 定向光照贴图的额外纹理与自定义 SH 系数各有自己的解码契约。 [Unity 定向光照贴图](https://docs.unity3d.com/6000.0/Documentation/Manual/LightmappingDirectional.html)
3. 在目标相机与低目标画质看接缝、漏光、Mip 缩小时的边缘和法线细节。遇到亮边先查 Lightmap UV 是否重叠、岛间距和足够的边缘扩张，再调采样数。记实际图集数量、格式及驻留量，涉及 AB 时冷启动复查真实纹理绑定。RevGame 的二维固定场景优先核对背景原画与已有区域遮罩能否表达需求。 [Unity Lightmap UV](https://docs.unity3d.com/6000.0/Documentation/Manual/LightingGiUvs-GeneratingLightmappingUVs.html) · [RevGame 背景索引](revgame-catalog.md)
