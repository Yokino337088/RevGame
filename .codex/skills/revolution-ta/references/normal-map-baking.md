# 高低模法线烘焙与切线

## 烘焙前锁定实际交付网格

1. 固定低模的三角形切分、平滑法线、硬边、用于法线贴图的 UV 和变换约定再烘焙。MikkTSpace 可以复现给定网格的切线基，但四边形换对角线会改变三角形内部的插值。自定义 Mesh 管线按面角接收切线和手性，重建索引时保留 UV、法线或切线符号不连续的顶点。LOD 简化后检查是否还能以相同方式解码；需要时按该 LOD 重烘。 [MikkTSpace 的切线、索引和三角化说明](https://github.com/mmikk/MikkTSpace/blob/3e895b49d05ea07e4c2133156cfa94369e19e409/mikktspace.h)
2. 先用一块有凹槽、硬边和邻近零件的低模测高到低的投射。Blender 中核对活动低模、所选高模、目标图像与 UV、Selected to Active 和输出法线空间。用 Cage 或射线距离覆盖应命中的高模，Cage 与低模保持顶点及面对应。逐项查漏投、穿到背面和命中邻件，必要时把邻件隔离后分组烘焙。用 UV 岛边缘和缩小后实际 Mip 确认留边。 [Blender Bake 源码](https://github.com/blender/blender/blob/6bd4c6e567dc7d1f1d9176be45fc05a0def7786c/source/blender/editors/object/object_bake_api.cc) · [Blender Cycles 烘焙说明](https://docs.blender.org/manual/en/5.0/render/cycles/baking.html)
3. 约定 Unity 保留 DCC 提供的切线，或用与烘焙一致的拓扑、法线与 UV 重建。法线贴图作为数据，按实际 Shader 的解包与平台格式导入。需要切换法线 Y 约定时，在交付链选一个明确的翻转点。手写 Shader 通过活动管线函数建立 TBN（切线、副切线、法线），检查 UV 镜像的 `tangent.w` 与对象负行列式对应的符号。处理非均匀缩放并在实际片元归一化。 [Unity 切线导入选项](https://docs.unity3d.com/2022.3/Documentation/ScriptReference/ModelImporterTangents.html) · [Unity 绿色通道翻转](https://docs.unity3d.com/cn/2022.3/ScriptReference/TextureImporter-flipGreenChannel.html) · [现有着色 Pass 的法线检查](stylized-shading.md#让所有-pass-画出同一表面)

## 用最小模型区分故障环节

Khronos 的 NormalTangentMirrorTest 提供切线，测试导入和渲染是否使用原切线。NormalTangentTest 省去切线，测试生成结果。沿项目正式导入入口做同类对照，并放入真实资产。斜光或带水平线的环境反射有助于发现方向翻转，哑光光照有助于判断硬边与平滑组。 [导入切线的镜像样例](https://github.com/KhronosGroup/glTF-Sample-Assets/blob/e124e8d8d7330a5372bc2b4d00d39a4a9d7997ea/Models/NormalTangentMirrorTest/README.md) · [生成切线的样例](https://github.com/KhronosGroup/glTF-Sample-Assets/blob/e124e8d8d7330a5372bc2b4d00d39a4a9d7997ea/Models/NormalTangentTest/README.md)

| 实际症状 | 优先对照 |
|---|---|
| 所有凸起都沿一个轴变凹 | 用已知方向的法线颜色验证 Y 约定，检查导入、压缩通道与 Shader 解包 |
| 只在 UV 镜像、负缩放、拼接或某个 LOD 出错 | 输出几何法线、切线符号和解包后的世界法线，查低模与实际导入的三角化、拆点、切线来源及变换 |
| 烘焙原图已出现邻件轮廓、漏块或重影 | 固定 UV 和输出后，逐项调整 Cage、距离和高模参与范围，先查看原图再进入 Unity |
| 近看对齐，远处接缝或高光变脏 | 用线性无压缩基线排除切线问题，再比岛外留边、目标 Mip、纹理格式和高光抗闪。 [纹理处理](distance-fields-and-texture-processing.md) · [高光抗闪](material-aliasing-and-taa.md) |

同一镜头保留高模参考、低模平坦法线和低模烘焙图三组画面。对正反面、镜像、压缩、LOD 与实际材质 Pass 做 A/B，交付前按需求复测目标 Player 或真实 AB。
