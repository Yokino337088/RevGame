# GitHub 技术美术项目参考

2026-11-19 核对 GitHub 仓库与具体源码。星数是当日快照，用来说明样本的社区关注度。设计和兼容性依据实现、版本和同条件测试。

| 项目 | 阅读到的做法 | 如何用在 Revolution |
|---|---|---|
| Unity Graphics · 3,029 ★ | URP Lit 分开定义 Forward、Depth、Shadow 等用途。Production Ready Lit 的 Shader Graph 样例把美术参数与 Target 绑定，说明样例与代码 Shader 的覆盖差异。 [URP Lit 源码](https://github.com/Unity-Technologies/Graphics/blob/0efc28ea742b1966b9dd9cc4489e58b986a13faf/Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader) · [Shader Graph 样例](https://github.com/Unity-Technologies/Graphics/blob/0efc28ea742b1966b9dd9cc4489e58b986a13faf/Packages/com.unity.shadergraph/Documentation~/Shader-Graph-Sample-Production-Ready-Lit.md) | 用现行管线先列 Pass、属性和样例场景。URP 可参考材质参数组织与验证方式。RevGame 的 Built-in Shader 继续按自己的 include、Pass 和 Renderer 实现 |
| Unity Boat Attack · 2,808 ★ | `WaterSystemFeature` 分别入队水面效果和焦散 Pass，设置绘制阶段，提供观察中间结果的调试分支。 [WaterSystemFeature](https://github.com/Unity-Technologies/BoatAttack/blob/6acf5f773a440030489cb5e2b3c009fb5fe1e8ce/Packages/com.verasl.water-system/Scripts/Rendering/WaterSystemFeature.cs) | 把水面的形状、扰动、反射和焦散分项观察，并记录各自缓存、Pass 和图形 API 需求。RevGame 的二维湖泊可以先验区域遮罩和局部扰动，不必启用相机空间水面所需的资源 |
| keijiro/Skinner · 3,594 ★ | 预制 Mesh 模板承载顶点与索引，Source 负责将蒙皮变形数据送入 GPU，Source Viewer 可以单独检查，再让粒子、轨迹、Glitch 消费。 [Skinner 设计](https://github.com/keijiro/Skinner/tree/4f1b8656985d89c92f31d20e93ca1b1446c4640e#readme) | 把可检查的输入、固定容量的绘制拓扑和材质表现分开。大规模效果先在同负载对照顶点数、纹理或缓冲与画质。采用旧项目的 GPU 路径前核对当前硬件和管线 |
| keijiro/KinoGlitch · 2,829 ★ | DigitalGlitch 的组件保有历史帧纹理，按节奏更新采样帧，写参数后 Blit。Shader 处理画面，组件处理状态与相机时序。 [渲染入口](https://github.com/keijiro/KinoGlitch/blob/e102950361c260aba8967d55f14212b5a70f4cce/Assets/Kino/Glitch/DigitalGlitch.cs) · [像素处理](https://github.com/keijiro/KinoGlitch/blob/e102950361c260aba8967d55f14212b5a70f4cce/Assets/Kino/Glitch/Shader/DigitalGlitch.shader) | 动态材质保留明确的效果状态与输入缓存，优化时测更新频率、分辨率、全屏面积及释放。原例使用 Built-in 相机回调，SRP 要重新确定 Pass 插入点 |
| lilToon · 1,611 ★ | Editor 预设与输入优化分开，`lilOptimizer` 检查实际材质及 AnimationClip 的材质引用和属性动画。 [优化入口](https://github.com/lilxyzw/lilToon/blob/e698a2f791bd28dd1aabf227c74f14bedeca3587/Assets/lilToon/Editor/lilOptimizer.cs) · [材质预设](https://github.com/lilxyzw/lilToon/tree/e698a2f791bd28dd1aabf227c74f14bedeca3587/Assets/lilToon/Presets) | 归纳可维护的材质预设。移除纹理、属性或变体前，查 Prefab、动画、逻辑路径、C# 运行期写入、关键词和平台选项。项目静态资产之外还要覆盖实际动态入口 |

还可以用 [Cyanilux URP 代码模板](https://github.com/Cyanilux/URP_ShaderCodeTemplates/blob/457b34127e0f4431275ebb0926513da049ec294b/URP_DiffuseLitTemplate.shader) 对照最小 URP 光照 Pass、`UnityPerMaterial`、贴图和 AlphaClip 的关联。这份额外模板面向 URP v10，写入新项目之前先用该项目当前 URP 版本做最小画面和构建验证。

## 从参考落到项目

1. 先找到需要解决的表现问题与版本匹配的源码。写下要借鉴的是数据输入、参数面板、预览样例、批处理、Pass 边界还是验证方法。
2. 保留项目现用的管线、素材风格、资源所有权与玩家路径，写一个同资产、同场景的小改动。分别对照图集 UV、颜色、混合、兼容和资源释放。外部代码或素材确实需要引入时，先核对该项许可和依赖。
3. 用 [同条件验收](diagnosis-and-verification.md) 比较前后画面、目标帧成本和包体。外部项目的结果只支持它自己的测试条件。RevGame 的已测结果集中在 [实践案例](revgame-cases.md)。

## candycat1992 的图形学实验

2026-11-30 盘点该账号的 15 个公开仓库。下列专题把有可复用内容的项目落到了制作步骤或验收样本，正文链接固定到本次阅读的源码提交。 [GitHub 公开仓库](https://github.com/candycat1992?tab=repositories)

| 来源 | 用到哪一部分 |
|---|---|
| `GetStartedWithShaders`、`NPR_Lab`、`PencilDrawing` | [风格化着色](stylized-shading.md) 的分层材质、导数抗锯齿、轮廓、排线和离线调子 |
| `LookdevCalibration`、`LightmapperToy` | [外观校准与光照烘焙](lookdev-and-baking.md) 的双端材质对照、LUT 往返和烘焙表达选择 |
| `Unity_Shaders_Book`、`Shadertoy_Lab`、`2DFluidSim` | [相机和程序化效果](camera-and-procedural-effects.md) 的深度与渲染阶段、输入绑定、局部图形与流体状态 |
| `OIT_Lab`、`LinkedListOIT` | [透明合成](transparency-and-oit.md) 的加权混合、深度剥离和每像素链表 |
| `candycat1992.github.io`、`dxbc_reader` | [烟雾序列帧](camera-and-procedural-effects.md#程序化图形与序列帧) 和 [抓帧排错](diagnosis-and-verification.md#从错误像素追到具体绘制) |

`MobileCartoonModeling` 无公开提交，`Virtual-SQL` 以数据保存为主，`sequential-vs-parallel-sort` 是 CUDA 排序算法对比。这三项没有直接对应的技术美术配方。

Unity 源例以 Built-in 和旧版 Post Processing 为主，Houdini、MATLAB 与图形实验代码各有自己的运行环境。按目标 Unity 版本、管线、图形 API 与真实 AB 重建输入、输出及验证。引用仅用于技术学习和追溯。复制或分发实现时核对代码许可与单独素材条款，公开可读的仓库须有明确授权才能复用其代码或资产。

## 动画、纹理与资产制作项目

2026-11-30 补充的源码入口固定到实际阅读的提交。按下表直接打开制作配方和验收样本。

| 来源 | 可迁移的做法 |
|---|---|
| `fuqunaga/VatBaker`、`sideeffects/SideFXLabs` | 固定顶点与帧映射、记录采样与播放参数，匹配烘焙模式和解码器。 [VAT 烘焙与播放](vertex-animation-and-mesh-vfx.md#烘焙和播放共享一份数据约定) |
| `keijiro/Smrvfx`、`Unity-Technologies/VisualEffectGraph-Samples` | 将变形表面取样和坐标变换共用于不同特效，并用角色极限姿势验证空间与裁剪。 [蒙皮表面特效](vertex-animation-and-mesh-vfx.md#让粒子沿实时蒙皮表面取样) |
| `Chlumsky/msdfgen`、`Chlumsky/msdf-atlas-gen` | 保留距离范围与图块坐标，在实际输出像素上验证尖角、细线与描边。 [距离场图标](distance-fields-and-texture-processing.md#距离场图标锐角和描边) |
| `ARM-software/astc-encoder`、`microsoft/DirectXTex` | 按通道语义测试压缩和实际格式，按材质 cutoff 评估 Mip 覆盖率。 [纹理处理](distance-fields-and-texture-processing.md#镂空覆盖透明软边与压缩) |
| `Parrot222/EndlessMeadow`、`Abdns/ImpostorSystem_Unity`、`Unity-Technologies/Graphics` | 固定草簇根点、世界风场与每相机裁剪，比较各档网格、卡片和多方向替身。 [植被与远景 LOD](vegetation-and-impostors.md) |
| `jastrz/MATmaker`、`Unity-Technologies/Graphics` | 按材质消费者打包通道，预览、保存和重导入各自验证，用统一规则同步材质状态。 [材质与贴图制作工具](material-authoring-tools.md) |

## 贴花、体积和大规模绘制项目

| 来源 | 可迁移的做法 |
|---|---|
| `Anatta336/driven-decals`、`ColinLeung-NiloCat/UnityURPUnlitScreenSpaceDecalShader`、`Kink3d/kDecals`、`Unity-Technologies/Graphics` | 在静态网格裁切、屏幕深度投影和随表面受光的渲染通道之间选择，明确接收面、投影范围与版本能力。 [网格贴花与屏幕空间投影](decals-and-surface-projection.md) |
| `SebLague/Clouds`、`SlightlyMad/VolumetricLights`、`phlippos/unity-urp-volumetric-fog`、`Unity-Technologies/Graphics` | 限定射线积分范围，验证低分辨率边缘、透射率、历史数据与失效。 [体积雾、云与重投影](volumetric-effects.md) |
| `Unity-Technologies/brg-shooter`、`ellioman/Indirect-Rendering-With-Compute-Shaders`、`Unity-Technologies/mdi-sample` | 从 CPU 提交、GPU 可见性与间接参数逐层验证收益，对不同图形 API 保留适合的绘制路径。 [实例提交与 GPU 遮挡裁剪](gpu-driven-rendering.md) |

## 地表法线与抗闪烁项目

| 来源 | 可迁移的做法 |
|---|---|
| `TokisanGames/Terrain3D`、`bgolus/Normal-Mapping-for-a-Triplanar-Shader`、`Unity-Technologies/Graphics` | 设计地表控制图和高度权重，统一三平面法线空间，用显式梯度控制随机块的 Mip。 [地表分层与三平面投影](layered-surface-materials.md) |
| `blender/blender`、`mmikk/MikkTSpace`、`KhronosGroup/glTF-Sample-Assets` | 将高低模射线投射、交付网格切线和法线解包分别验证，复用成对的镜像与生成切线测试方法。 [高低模法线烘焙与切线](normal-map-baking.md) |
| `google/filament`、`Unity-Technologies/Graphics`、`playdeadgames/temporal`、`GPUOpen-Effects/FidelityFX-FSR2` | 先从当前帧定位轮廓、纹理和高光闪烁，再核对运动向量和历史权重，把短时发光与透明叠加作为时序验收样本。 [材质抗闪烁与时间抗锯齿](material-aliasing-and-taa.md) |
