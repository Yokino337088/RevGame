# 材质抗闪烁与时间抗锯齿

## 先找闪烁进入画面的阶段

锁定分辨率、相机、曝光、时间和动画进度，保留原始材质的静帧和一段慢速移动。看未经后处理的颜色、深度、已解码法线、粗糙度、运动向量和最终画面。逐项关闭细节贴图、程序噪声、Bloom 或锐化及历史积累，直到能用一个改动重现差异。

| 问题 | 制作路径 |
|---|---|
| 轮廓、发丝与镂空远处爬边 | 先看真实几何覆盖和 Alpha Clip 的 Mip，再比较管线可用的几何抗锯齿。程序阈值、环边或细线按屏幕像素覆盖平滑。 [镂空覆盖](distance-fields-and-texture-processing.md#镂空覆盖透明软边与压缩) · [程序图形](camera-and-procedural-effects.md#程序化图形与序列帧) |
| 斜视地表、花纹或流动贴图闪烁 | 先对照正确 Mip、采样梯度和斜视过滤，观察缩小后的输入本身。规律性很高的细节或噪声可按目标像素覆盖逐渐衰减。随机扰动应有稳定的空间锚点与连续的时间输入，降低帧率后观察速度与读图是否保留。 [地表去平铺](layered-surface-materials.md) |
| 金属高光、清漆或细法线只有在移动时冒亮点 | 固定灯光和环境图，关闭法线贴图，从光滑球体与缓变粗糙度开始辨别几何与纹理两类变化。几何法线在一个像素内转动过快时，根据屏幕导数估计法线变化，受控增大有效粗糙度。法线贴图引起的闪烁另查其 Mip 或法线方差对粗糙度的贡献。保持各材质的粗糙度定义一致，避免重复补偿。 [Filament 针对几何法线的高光抗锯齿](https://github.com/google/filament/blob/c9a0f7a0868fe76e023b46696317d3e1636ddc8e/shaders/src/surface_shading_lit.fs) · [Unity 法线方差与粗糙度过滤](https://github.com/Unity-Technologies/Graphics/blob/09e812d2cbd497aa507fe67c07319cd9e384388c/Packages/com.unity.render-pipelines.core/ShaderLibrary/CommonMaterial.hlsl) |
| 只在开启时间抗锯齿（TAA）时出现残影、软化或恢复太慢 | 先查运动向量、深度、抖动和历史有效性，再查曝光、锐化或 Canvas 的合成位置，按下节取证。 |

## 验证时间抗锯齿的输入与历史

1. 优先用所装管线支持的相机抗锯齿和调试能力。Playdead 的旧 Built-in 示例把相机抖动、速度与历史采样拆开。现代 URP 实现从当前颜色、运动向量、深度和历史取样，并按质量级控制邻域处理。用场景里一台移动相机和一个独立移动物体验证正负运动方向、UV／像素单位、渲染比例以及抖动补偿是否一致。 [Playdead 的抖动](https://github.com/playdeadgames/temporal/blob/4795aa0007d464371abe60b7b28a1cf893a4e349/Assets/Scripts/FrustumJitter.cs) · [历史重投影与邻域裁剪](https://github.com/playdeadgames/temporal/blob/4795aa0007d464371abe60b7b28a1cf893a4e349/Assets/Shaders/TemporalReprojection.shader) · [URP TAA 着色器](https://github.com/Unity-Technologies/Graphics/blob/09e812d2cbd497aa507fe67c07319cd9e384388c/Packages/com.unity.render-pipelines.universal/Shaders/PostProcessing/TemporalAA.hlsl)
2. 分别抓相机移动、物体移动和蒙皮或 VAT 形变时的运动向量，确认目标管线是否有对应的 MotionVectors Pass 或其它速度来源。顶点风动、溶解边界和程序光纹会改变画面，应检查实际速度与可见覆盖。需要前一帧顶点位置时，使用对应的上一帧动画状态、时间和变换。从相机第一次接管、暂停恢复、传送和分辨率变化分别验证历史是否仍有效。 [URP 运动向量计算](https://github.com/Unity-Technologies/Graphics/blob/09e812d2cbd497aa507fe67c07319cd9e384388c/Packages/com.unity.render-pipelines.universal/ShaderLibrary/MotionVectorsCommon.hlsl) · [各 Pass 的形变一致性](stylized-shading.md#让所有-pass-画出同一表面)
3. 半透明粒子、界面和短时发光各自在实际注入点测试。某些时间升采样路径支持 reactive mask，用于提示当前帧变化而深度或运动向量覆盖不足的区域。AMD FSR2 的积累代码用它减少历史贡献。只有项目所用的上采样器支持相应输入时才接入，先看遮罩与当前贡献，再检查拖影和闪烁的取舍。 [AMD FSR2 的 Reactive Mask 接口与约定](https://github.com/GPUOpen-Effects/FidelityFX-FSR2/blob/1680d1edd5c034f88ebbbb793d8b88f8842cf804/README.md#reactive-mask) · [实际积累运算](https://github.com/GPUOpen-Effects/FidelityFX-FSR2/blob/1680d1edd5c034f88ebbbb793d8b88f8842cf804/src/ffx-fsr2-api/shaders/ffx_fsr2_accumulate.h)

在固定曝光和路径下录静止、慢扫、快速转向、遮挡解除和新开相机的第一帧。记录实际渲染比例、动态分辨率变化、AA 选项、历史 RT 和 GPU 开销，比较项目实际的轴向细线、发光、棋格与警示图形。截图用于确认结构与亮度，连续帧用于确认爬边、闪点及残影持续时间。RevGame 的棋盘流光、粒子或预警先用局部材质抗闪与稳定时间输入，沿真实玩法检查辨识度。
