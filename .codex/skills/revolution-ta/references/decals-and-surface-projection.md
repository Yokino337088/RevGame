# 网格贴花与屏幕空间投影

## 按接收面和材质需求选路径

| 要做的画面 | 先试的实现与边界 |
|---|---|
| 棋盘选区、固定地面印记、单张 Sprite 上的动态纹样 | 使用已有平面网格、Sprite 或接收材质中的遮罩。只更新表现参数，沿原有业务断言范围、预警和命中。用地面遮挡与镜头缩放验实际图层。 [RevGame Boss 预警与棋盘 Shader](revgame-catalog.md) |
| 道路标线、墙面接缝或需贴合固定曲面的细节 | 在编辑态将接收网格裁到投影体内，生成带投影 UV 的贴花网格。这样可指定接收网格。接收几何变化后重投影，移动对象上的局部绘制可随父对象变换。蒙皮或实时变形需要独立的跟随方案。 [Driven Decals 的网格投影和角度淡化](https://github.com/Anatta336/driven-decals/blob/4a70ad783bd5c95d9d43ed9c90654251766db17c/Documentation~/DrivenDecals.md) · [生成入口](https://github.com/Anatta336/driven-decals/blob/4a70ad783bd5c95d9d43ed9c90654251766db17c/Runtime/DecalMesh.cs) |
| 运行时新增可跨多个不透明网格的颜色印记 | 优先查正在使用的 Renderer 是否已有 Decal Feature，或用局部投影盒从场景深度重建接收点。自定义前先确认可见接收层、相机时点和目标平台。 [URP Unlit 屏幕空间贴花源码](https://github.com/ColinLeung-NiloCat/UnityURPUnlitScreenSpaceDecalShader/blob/11b2e58c09bd869fd7dd4c7c098eea2256ae9c3e/URP_NiloCatExtension_ScreenSpaceDecal_Unlit.shader) |
| 贴花要随场景受光，改变底色、法线或金属度、遮蔽与光滑度（MAOS） | 先选当前管线支持的材质通道。URP 的 DBuffer 可将贴花数据交给不透明着色，结合版本核对 DepthNormals 预通道、附件成本、表面选项与接收支持。Screen Space 使用的法线来源、支持通道与 Forward／Deferred 路径有关，按所装 URP 版本核对。 [URP 14 Decal Feature](https://docs.unity3d.com/Packages/com.unity.render-pipelines.universal@14.0/manual/renderer-feature-decal.html) · [渲染分支和参数源码](https://github.com/Unity-Technologies/Graphics/blob/09e812d2cbd497aa507fe67c07319cd9e384388c/Packages/com.unity.render-pipelines.universal/Runtime/RendererFeatures/DecalRendererFeature.cs) |

kDecals 的旧示例把 Forward、GBuffer 拷贝和 GBuffer 混合拆成不同 Pass，部分实现依赖当时 URP 的内部字段。迁移可以沿用分阶段调试法，经当前版本的公开入口确认活动 Renderer、渲染事件、资源读写与接收层。 [kDecals 渲染入口](https://github.com/Kink3d/kDecals/blob/d9f3399f64fb9cd5f98ebfcd482d3132fcc3f483/Runtime/KDecalRendererFeature.cs)

## 自定义深度投影与验收

1. 先显示接收面深度，再显示重建的世界点和投影局部坐标。用活动相机的逆视投影，以及正确的 NDC、reversed Z、实际渲染尺寸。把点变换到以投影盒为基准的局部空间，在各轴按半尺寸裁切并处理天空或无有效深度处。投影平面的两轴生成 UV，再映射图集的子区域。 [相机深度重建](camera-and-procedural-effects.md#深度重建与屏幕边缘)
2. 通过接收者设置、指定层或接收遮罩限制落点。渲染层与 GameObject 层按实际用途分别检查。斜面拖伸可以按接收面法线与投影方向的夹角淡化。若从深度导数重建法线，用几何断边检查跨物体取样导致的黑边或跳变。重叠贴花写明混合和优先级，动态回池时清理贴图、颜色、矩阵与计时。 [kDecals 池对象的启停](https://github.com/Kink3d/kDecals/blob/d9f3399f64fb9cd5f98ebfcd482d3132fcc3f483/Runtime/DecalProcessor.cs)
3. 用交界的地板和墙、有遮挡的接收面、透明物、多个叠放贴花和背面组成验收场景。走透视／正交、相机进入投影盒、近平面穿盒、渲染比例切换及退出重入。透明接收或遮挡以当前 Pass 实际包含的深度与材质为准。网格方案检查几何贴合和深度冲突，屏幕方案看重建、裁切与混合结果。
4. 固定画面逐个增加贴花，测屏幕面积、重叠数、目标 GPU 帧耗和深度／法线预通道或额外 RT 成本。移动端对比实际 tile GPU 的画面与耗时。画面为固定平面时，可用同一美术图案对照局部材质路径。
