# 透明合成与 OIT

## 先在实际绘制路径定位

在同一镜头叠放两个不同颜色的半透明面、一个不透明挡板和真实出错的对象。记录像素是否在对象间、单一网格内部或 UI 层级出错。用 Frame Debugger 读队列、排序距离或 Sorting Layer、前后面、ZTest、ZWrite、Alpha 来源与颜色混合。黑白背景都出现轮廓色错时，先比纹理边缘和直通／预乘 Alpha。Alpha 混合正确后，才用旋转镜头看跨物体排序和网格自遮挡。uGUI 的遮罩和合成仍走实际 Canvas。 [Shader 与材质的混合约定](shader-and-material.md#选管线pass-和属性)

| 需要表达的可见性 | 首选比较及边界 |
|---|---|
| 栅栏、硬叶片、镂空贴纸 | 使用 Alpha Clip 表达有或无覆盖，并在颜色、深度、阴影和描边通道使用同一阈值。形状移动时观察边缘与透空，支持且开启 MSAA 时才评估 Alpha-to-Coverage |
| 平面图层、UI 或少量独立透明对象 | 遵循项目的排序和遮罩，必要时按美术允许的方式拆网格或正反面。单网格内部相交时，切换队列通常只能改变整个绘制的顺序 |
| 只想保留单模型最外透明表面 | 试 `ColorMask 0` 的深度预写，再验证颜色 Pass 的深度比较与边缘裁剪。该方案会遮掉后层，尤其要检查两面都该透出时、自相交时以及其他透明物接近时。 [深度预写样例](https://github.com/candycat1992/Unity_Shaders_Book/blob/6b990d0a29f4dcd33de7ae5b27fa436682e5ee04/Assets/Shaders/Chapter8/Chapter8-AlphaBlendZWrite.shader) |
| 大量相交的烟雾、薄纱或多层透明 | 标准排序频繁跳变且确实需要保留多层时，比较普通透明与局部或相机级的顺序无关透明（OIT）。记录参与的对象和合成阶段，确保这些对象没有被默认透明队列重复合成 |

## 三类 OIT 的成本与验收

- **加权混合。** 对参与片元累加 `RGB × Alpha × 权重` 和 `Alpha × 权重`，另算透射率 `T = ∏(1 - Alpha)`。合成时用累积 Alpha 归一化颜色，背景贡献为 `T`，透明颜色的覆盖为 `1 - T`。累积清零、透射率清一，保留不透明深度遮挡。原例用两次透明绘制得到累积与透射率，也可在目标设备支持独立混合等条件下评估 MRT。算法是近似，对高不透明度和颜色差异大的重叠面，需比较遮色、饱和、精度与近平面权重。 [OIT_Lab 加权混合源码](https://github.com/candycat1992/OIT_Lab/tree/54a2e5272dc5457bb01bdef7cc1b4f42c4eb73ad/Assets/OIT/WeightedBlended) · [McGuire 与 Bavoil 的论文](https://jcgt.org/published/0002/02/09/)
- **深度剥离。** 按深度多次绘制，每层过滤已找到的较近透明深度，再按深度合成。用少层样本作为对照，测超出层数时会丢失什么。原样例用 MRT 记录颜色与深度，层数会增加重复绘制、RT 和合成开销。重叠共面时核对深度比较与偏差。 [OIT_Lab 深度剥离源码](https://github.com/candycat1992/OIT_Lab/tree/54a2e5272dc5457bb01bdef7cc1b4f42c4eb73ad/Assets/OIT/DepthPeeling)
- **每像素链表。** 用每像素表头、全局节点池与计数器保存片元，再逐像素排序合成。先验证目标 API 的片元随机写、原子操作与资源绑定，再定义全局容量、每像素遍历上限、溢出降级、每帧重置和多相机隔离。原型按首帧尺寸分配，迁移时把 resize、错误路径与释放纳入测试。按示例的 4 字节表头和 24 字节节点估算，1080p、平均每像素预留 4 个全局节点约占 198 MiB，合成 RT 与其他开销另计。 [LinkedListOIT 的缓冲、片元写入和合成](https://github.com/candycat1992/LinkedListOIT/tree/1f081e18a4ee02939005ec4326e3e8b990b688b5/Assets/LinkedListOIT)

把两个不同颜色的透明物交换提交顺序并固定镜头和深度，比较结果，再用相交物、双面材质、不同层数、低 Alpha 和近乎不透明的片元做对照。依次抓不透明底图、透明累积与覆盖、合成图。按目标分辨率和重叠密度测 GPU 帧耗时、绘制次数、RT 或缓冲峰值，记录不支持时走哪条同等可读的材质路径。移动端核对格式、混合和附件能力，WebGL 走其实际支持的像素路径和 Player 实测。 [Unity Web 图形支持](https://docs.unity3d.com/6000.0/Documentation/Manual/webgl-graphics.html)
