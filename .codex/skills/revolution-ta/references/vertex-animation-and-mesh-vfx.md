# VAT 与蒙皮表面特效

## 按动画和特效的用途选方案

固定拓扑、可离线采样的重复动画可以试顶点动画纹理（VAT）。大量相同动作的远景角色、装饰物和固定演出的布料比较适合。需要临场 IK、精确挂点、频繁动作混合、命中同步或实时形变时，先沿现有动画系统；需要让特效跟随实时变形时，用蒙皮表面采样。RevGame 的 Sprite 动画或棋盘特效先复用现有序列帧、材质参数和池，按相同数量及画面比较收益。

## 烘焙和播放共享一份数据约定

1. 先锁定输入网格、顶点顺序、动画片段、采样率、坐标系和根运动处理。用临时副本采样，结束后清理副本与临时 Mesh。固定拓扑的基础方案让纹理横轴对应顶点 ID、纵轴对应帧；可使用 UV 存顶点查找坐标，也可由顶点 ID 推导。导入优化、Mesh 合并或换 LOD 后复查顶点映射，LOD 须有自己的有效映射或烘焙数据。 [VatBaker 的逐帧采样](https://github.com/fuqunaga/VatBaker/blob/9c5f1ca35200557d45df855f60e7b89105cbb7e2/Packages/ga.fuquna.vatbaker/Editor/VatBakerCore.cs)
2. 对齐顶点列的 texel 中心。要插帧时，按帧轴取相邻帧并用片段内的分数插值，或用受控的双线性采样实现；拼接多片段时检查片段首尾和跨行布局，杜绝从相邻片段或顶点列混入。循环片与单次片分别定义尾帧、回绕与重置。位置、法线、旋转和 Pivot 是数据，使用线性格式、显式 LOD 和与编码匹配的过滤。分别确认全精度位置、半精度或量化的位置误差。法线插值后按需归一化，有法线贴图时一起核对切线基。 [顶点 ID 与帧索引的播放实现](https://github.com/fuqunaga/VatBaker/blob/9c5f1ca35200557d45df855f60e7b89105cbb7e2/Packages/ga.fuquna.vatbaker/Shader/Vat.hlsl)
3. 固定拓扑、刚体碎块和变化拓扑的 VAT 有独立编码。刚体方案要匹配静止顶点、Pivot、旋转和位移的坐标空间；变化拓扑方案需要导出器定义的查找与顶点映射。接 SideFX 时把导出模式、版本、纹理与解码器视为一组，单独用几个已知姿势校验。 [SideFX Labs 的 Unity VAT 解码](https://github.com/sideeffects/SideFXLabs/blob/2d5741fe116fd714e9610d337cbe2b8e710237e0/unity/shaders/URP/Editor/Shaders/VAT_Utilies.hlsl)
4. 用所有代表帧的形变包围输入网格，并为额外位移留空间。对编译目标核对最大纹理尺寸、顶点阶段采样、格式和具体实例化路径。位置与法线各一张、4,000 顶点 × 120 帧、两张 `RGBAHalf` 估算约 7.3 MiB，按纹理实际尺寸、补齐和平台驻留量复核。与原动画做同数量、同姿势对照，记录 Animator/蒙皮 CPU、渲染提交、GPU 采样和纹理驻留。验裁剪边缘、循环接缝、动画暂停和 [各 Pass 的形变一致性](stylized-shading.md#让所有-pass-画出同一表面)。

## 让粒子沿实时蒙皮表面取样

Smrvfx 将蒙皮取样和坐标变换封装进子图，由粒子和线条分别消费。Unity 官方样例在同一个角色上演示多种效果，可以沿场景绑定反查实际的 Renderer 和 Graph。 [Smrvfx 变换子图](https://github.com/keijiro/Smrvfx/blob/1a6f21445599a49f717faac1e1e0ab69465834d1/Assets/VFX/Transformed%20SMR.vfxoperator) · [Unity 官方角色表面特效样例](https://github.com/Unity-Technologies/VisualEffectGraph-Samples/tree/bcd800405c1b019654a0af3b4b8bd68fec590b4b/Assets/Samples/EllenSkinnedMesh)

- 初始发射只取一次位置和方向。需要一直贴在表面时，为粒子保留稳定的三角形与重心坐标等标识，在更新阶段用同一位置重取样；均匀覆盖要按表面面积分配采样概率。改网格或 LOD 时重建映射或重启对应效果。先用少量点在肩、指尖和脚底检查，再提高容量。
- 读当前 VFX Graph 版本的取样空间和 Root Transform 选项，只做一次必要的局部／世界转换。绑定实际 `SkinnedMeshRenderer`，验证根旋转、缩放和实际姿势。用前后帧位置求速度时确认历史有效，切镜、传送、重绑或第一次显示时重置历史。 [Unity Sample Skinned Mesh](https://github.com/Unity-Technologies/Graphics/blob/09e812d2cbd497aa507fe67c07319cd9e384388c/Packages/com.unity.visualeffectgraph/Documentation~/Operator-SampleSkinnedMesh.md)
- Systems 的 bounds 要含粒子寿命内的移动与尺寸。用极限姿势、缩放、镜头出入画和停止重入确认裁剪与清理，同时测保守包围盒带来的额外模拟成本。按目标管线与设备检查 VFX Graph 支持和运行时材质，必要时比较少量 CPU 粒子、静态采样点或烘焙序列帧。 [Unity VFX Bounds](https://github.com/Unity-Technologies/Graphics/blob/09e812d2cbd497aa507fe67c07319cd9e384388c/Packages/com.unity.visualeffectgraph/Documentation~/visual-effect-bounds.md)
