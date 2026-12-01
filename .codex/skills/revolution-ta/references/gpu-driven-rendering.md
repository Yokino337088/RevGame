# 实例提交与 GPU 遮挡裁剪

## 用帧数据选绘制路径

| 实测情况 | 先试的路径 |
|---|---|
| 同材质对象的状态提交偏高，数量仍可控 | 先检查 SRP Batcher、常规实例化、分组及材质实例。用 Frame Debugger 确认真正的分组和 Renderer。SRP Batcher 降低状态提交的 CPU 成本，是否减少绘制次数由实际路径决定。 [材质装配与批处理](shader-and-material.md#材质装配与所有权) |
| 需要自行持有大量实例数据，按视图生成绘制命令 | 已用 SRP 且适配的 Renderer 可查 GPU Resident Drawer；需要管理自定义实例布局与可见列表时评估 BatchRendererGroup（BRG）。官方 BRG 样例由 CPU Jobs 准备实例数据，说明采用 BRG 时仍可能由 CPU 组织可见性与提交。 [BRG Shooter 的缓冲与绘制回调](https://github.com/Unity-Technologies/brg-shooter/blob/f55f6e985bf73b0a3c23b95030e890874e552c45/Assets/Scripts/BRG_Container.cs) · [Unity 2022.3 BRG](https://docs.unity3d.com/2022.3/Documentation/Manual/batch-renderer-group.html) |
| 实例数量大、CPU 准备或读回可见数成为瓶颈 | 用 Compute 选可见实例与 LOD，将可见数写入间接参数，在 GPU 上保留原数据和紧凑索引。支持的后端再评估合并多个子绘制。 [旧版 Unity 间接绘制示例](https://github.com/ellioman/Indirect-Rendering-With-Compute-Shaders/blob/70ef6d20b71d91c40a95a79a53a2f463256fc5f4/Assets/Scripts/IndirectRenderer.cs) · [Unity RenderMeshIndirect](https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Graphics.RenderMeshIndirect.html) |

## 把实例数据、可见列表和绘制参数接通

1. 先用同一网格、材质和镜头跑通少量实例。记录几何分组、实例 ID、变换矩阵、逐实例美术参数、缓冲 stride 与计数。明确紧凑列表的元素是原实例 ID 还是拷贝后的数据，避免 Shader 把列表索引用作原 ID。BRG 的 metadata 偏移、窗口大小与目标缓冲类型一起验证。材质、Mesh、批次和缓冲跟随其所有者释放，回调及 Jobs 完成后再重建。
2. 加视锥、距离和 LOD 后再加遮挡。对每台相机或视图明确列表与参数的归属，按帧或视图重置计数。整体 bounds 覆盖实例可见范围，每物体 bounds 覆盖最大形变。为列表容量和每条命令的实例数设上限，同时记录溢出。检查空列表、最大负载、替换资源、同帧多相机和阴影的独立可见范围。
3. 官方 Multi Draw Indirect（MDI）样例以 `layer × LOD × cell` 组织子绘制，并支持用 GPU 计数限制实际执行的子绘制数。该样例的工程版本是 Unity `6000.7.0b9`，MDI 要求 Unity Graphics Kernel 下的 Vulkan，GPU 计数缓冲还需要单独的设备能力。通用思路是按能被独立剔除的粒度组织绘制。项目实际 API、参数结构和能力以安装版本和目标 Player 为准，能力不足时用已有单条间接绘制或实例化。 [MDI 样例支持范围与回退](https://github.com/Unity-Technologies/mdi-sample/blob/270d4e37707d1aec9038ff800b6c15fab60cfa75/README.md) · [子绘制与实例归类实现](https://github.com/Unity-Technologies/mdi-sample/blob/270d4e37707d1aec9038ff800b6c15fab60cfa75/Assets/Resources/ComputePrepass.compute)

## 用 Hi-Z 做保守遮挡裁剪

- 从目标视图可用的不透明深度构建深度金字塔。用于证明整个区域被遮挡时，每个区域保留最远的深度，常规设备深度通常取最大值，reversed Z 取最小值。投影 bounds 后按覆盖范围选择 Mip，并覆盖需要比较的格子。只有对象最近点仍在整个区域的遮挡深度后方才剔除。近平面相交、投影范围不完整、深度背景或上一帧数据失效时保留可见，优先避免应画对象消失。 [Hi-Z 分级构建](https://github.com/ellioman/Indirect-Rendering-With-Compute-Shaders/blob/70ef6d20b71d91c40a95a79a53a2f463256fc5f4/Assets/Scripts/HiZBuffer.cs) · [屏幕包围范围与遮挡测试](https://github.com/ellioman/Indirect-Rendering-With-Compute-Shaders/blob/70ef6d20b71d91c40a95a79a53a2f463256fc5f4/Assets/Shaders/02_CullingCS.compute) · [Unity 的设备深度约定](https://docs.unity3d.com/2022.3/Documentation/ScriptReference/SystemInfo-usesReversedZBuffer.html)
- 使用上一帧深度时，记录它对应的相机、矩阵、尺寸和时间。切镜、缩放、动态遮挡物离开和对象从遮挡后露出必须单独测。兼容的 URP 若已有 GPU Occlusion，优先用该版本的设置与调试视图确认实际覆盖。 [Unity 6 URP GPU 遮挡裁剪](https://docs.unity3d.com/cn/6000.0/Manual/urp/gpu-culling.html)
- 在固定镜头路径实测无遮挡、高遮挡、穿越遮挡边缘三段，逐层开启视锥、LOD、Hi-Z。看提交线程耗时、深度金字塔、Compute、绘制 GPU 时间、各 LOD 可见数和峰值缓冲。出现收益时同时验影子、反射、视口边缘及接近相机的对象。调试读回用于解释计数，性能采样关闭逐帧同步读回。 [Revolution 同条件测量](../../revolution-performance/references/measurement.md)
