# 植被与远景 LOD

## 植被风动和密度

先用项目的 Terrain Details 或实例化 Mesh 基线取得可接受的近景。EndlessMeadow 的源码把根点生成、逐相机可见性、按距离选用不同草簇网格和风动着色分开。项目可先沿用它的分工来找成本来源。 [草地根点和裁剪 Compute](https://github.com/Parrot222/EndlessMeadow/blob/a4b6cbb5ef47c793a1eb482a1f7e80e77b89bf8a/Shaders/MeadowGrass.compute) · [实例与相机提交](https://github.com/Parrot222/EndlessMeadow/blob/a4b6cbb5ef47c793a1eb482a1f7e80e77b89bf8a/Runtime/MeadowGrass.cs)

1. 用网格高度、顶点色或空闲 UV 保存根到梢的弯曲权重和局部 Pivot。根部保持固定，世界位置控制共享阵风，相同实例的稳定随机种子控制相位与强度。草簇从相机离开再返回时应保持分布。检查地形斜坡、非均匀缩放和远近阴影同步。 [世界空间风场实现](https://github.com/Parrot222/EndlessMeadow/blob/a4b6cbb5ef47c793a1eb482a1f7e80e77b89bf8a/Shaders/MeadowGrassCommon.hlsl) · [Unity SpeedTree 8 风动与 Billboard 子图](https://github.com/Unity-Technologies/Graphics/blob/09e812d2cbd497aa507fe67c07319cd9e384388c/Packages/com.unity.shadergraph/Documentation~/SpeedTree8-SubGraphAssets.md)
2. 网格 LOD 先减少草簇顶点与实例数，再比较 alpha clip 卡片、远处地面色调或低频覆盖。换挡依据优先用项目实际的屏幕大小或距离约定。卡片面数少时仍需量透明像素覆盖，交叉淡化过渡期要测两级同时绘制的峰值。用慢速纵向移动和扫镜确认变密、变亮、轮廓跳变及 Mip 覆盖。 [URP 抖动交叉淡化实现](https://github.com/Unity-Technologies/Graphics/blob/09e812d2cbd497aa507fe67c07319cd9e384388c/Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl) · [保留镂空覆盖](distance-fields-and-texture-processing.md#镂空覆盖透明软边与压缩)
3. 已证实瓶颈在大数量绘制提交时，再评估 GPU 裁剪与间接绘制。生成缓冲与每相机可见列表各自管理，计数在对应相机和帧清理。整体绘制 bounds、每实例 bounds 与视锥测试都覆盖最大风动位移。用固定路径对照阴影相机、反射相机和多摄像机，检查能力、每档可见数量、提交数、GPU 时间、缓冲占用和退出释放。目标平台能力不足时，保留普通实例化、低密度草簇或已烘焙的远景。

## 用多视角替身替换远处网格

先比较原网格、减面 LOD、单角度 Billboard 和多视角替身（Impostor）。只在多个可见方向确实影响轮廓时再加视角图组。八面体投影把视线方向映射到二维网格，可以按相邻方向选三帧并混合。全向可见的物体与只从上方或水平观察的物体各自决定覆盖范围。 [ImpostorSystem 的视角采样与深度重建](https://github.com/Abdns/ImpostorSystem_Unity/blob/6dc00893879b9f729d4304e1cacebb4ae13ebc3b/Assets/ImpostorSystem/Shaders/Runtime/ImpostorAlgo.hlsl)

| 环节 | 核对内容 |
|---|---|
| 烘焙 | 固定 Pivot、实际几何包围范围、正交捕获镜头和视角次序。分别输出颜色／Alpha 与需要的法线／深度，记录法线空间和深度范围。扩张各帧的边缘颜色和数据，避免缩小时从邻格取样。该源码的捕获使用 URP GBuffer，借鉴前按目标管线确认捕获入口。 [图集捕获和扩张](https://github.com/Abdns/ImpostorSystem_Unity/blob/6dc00893879b9f729d4304e1cacebb4ae13ebc3b/Assets/ImpostorSystem/Services/ImpostorBaker/Source/ImpostorAtlasRenderer.cs) |
| 播放 | 用同一套坐标及视角布局解码。先验证相邻帧混合，再按需求增加深度重建或重新打光。参与的深度、阴影和颜色 Pass 要在目标镜头下维持预期遮挡。测试正交与透视、俯仰变化、八面体接缝、逆光和贴近山脊/建筑时的穿插。 [运行时各 Pass](https://github.com/Abdns/ImpostorSystem_Unity/blob/6dc00893879b9f729d4304e1cacebb4ae13ebc3b/Assets/ImpostorSystem/Shaders/Runtime/ImpostorURP.shader) |
| 验收 | 用同一场景推近、拉远和转圈，保存换挡前后帧。量目标分辨率下的阴影与 GPU 成本、覆盖面积、实例数、贴图页和内存。图组帧数、每帧分辨率、材质采样次数有各自成本，移动端先用最小足够的图组，按真实 AB 查依赖。 |

RevGame 中只从固定镜头看到的二维背景，先用项目已有的背景层、区域遮罩和局部风动表达远景。 [RevGame 背景 Shader 索引](revgame-catalog.md)
