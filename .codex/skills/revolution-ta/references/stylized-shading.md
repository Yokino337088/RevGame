# 风格化着色

## 用一组镜头做材质样板

用球体看明暗分带和高光，再用目标网格看面部、硬边、UV 接缝及蒙皮。固定相机、曝光和环境，先只开主光。按底色、光照分带、投影衰减、高光、边缘光、描边的顺序叠加，每加一层就能单独观察该层。交给美术的参数用可读范围，区分控制分带位置的阈值与控制每档颜色的贴图或 Ramp。 [GetStartedWithShaders 的分步 Shader](https://github.com/candycat1992/GetStartedWithShaders/tree/c79d636809671696d010974f9a82b545075d74ce/Assets/StepByStep)

| 表现 | 制作选择 | 验收镜头 |
|---|---|---|
| 卡通明暗和高光分带 | 分别量化 `N·L` 和高光信号。硬阶梯在 `step` 阈值附近跳变时，以片元内未量化信号的 `fwidth` 估计过渡宽度，给宽度保留正的下限，再围绕阈值做 `smoothstep`。先算导数再做按像素的分支或裁剪，避免邻像素进入不同分支 | 录慢速转光、相机拉远与低渲染比例。观察明暗线有无跳闪，小面积高光有没有消失。用灰度输出比较原信号、分带和阴影衰减 |
| 冷暖插画与可控高光 | 以连续光照在冷暖色之间过渡，为高光保留更亮的范围。需要可塑形状时，在有明确切线方向的网格上调高光位置、形状和阈值 | 灰球先看冷暖与明度，旋转镜头和模型再验高光是否按约定沿表面移动 |
| 角色外轮廓 | 先评估外壳描边。沿指定法线膨胀，剔除正面，单独说明宽度是物体、视空间单位还是屏幕像素。需要内轮廓或跨物体轮廓时，再评估 [相机深度和法线边缘](camera-and-procedural-effects.md#深度重建与屏幕边缘) | 远近镜头、不同渲染比例、褶皱和网格接缝。检查蒙皮动画、镜像缩放、镂空发片与旁边更近的物体 |
| 平面法线与线框 | 平面着色可由导入阶段拆开需要独立法线的顶点，线框可将三角形的重心坐标写入空闲顶点通道，再在片元按屏幕宽度求边缘覆盖。Geometry Shader 方案取决于实际图形 API，可以用离线网格处理适配没有该阶段的平台 | 记录新增顶点、索引、顶点流与蒙皮成本。看细长三角形、缩放、近裁面、小尺寸和亚像素线宽 |
| 表面排线与铅笔感 | 需要笔触附着模型时，用物体 UV 和按明暗组织的笔触纹理，在相邻档之间过渡。需要生成静态插图时，将方向笔触与灰阶调子拆开离线处理后合成，按资产用途选择分辨率和采样方式 | 检查 UV 接缝、Mip 过渡、运动时笔触是否游动、灰阶层次是否保留。离线输出在真实 UI 缩放和目标纹理压缩下复查 |

抗锯齿处理可参考 NPR_Lab 的漫反射和高光代码。迁移时把每个阈值的输入保留为同一个连续信号，按项目需要处理带间过渡。线框样例在几何阶段计算边距，离线重心坐标是面向目标平台的替代实现。排线样例使用多档纹理，加纹理和采样前先测当前入屏面积。 [抗锯齿卡通着色](https://github.com/candycat1992/NPR_Lab/blob/df493d15ff2e1e34ddf179f98caf8cf81e21d9d3/Assets/Shaders/AntialiasedCelShading.shader) · [冷暖调子](https://github.com/candycat1992/NPR_Lab/blob/df493d15ff2e1e34ddf179f98caf8cf81e21d9d3/Assets/Shaders/ToneBasedShading.shader) · [可塑高光](https://github.com/candycat1992/NPR_Lab/blob/df493d15ff2e1e34ddf179f98caf8cf81e21d9d3/Assets/Shaders/StylizedHighlights.shader) · [线框与排线代码](https://github.com/candycat1992/NPR_Lab/tree/df493d15ff2e1e34ddf179f98caf8cf81e21d9d3/Assets/Shaders) · [PencilDrawing 的笔触与调子分解](https://github.com/candycat1992/PencilDrawing/blob/bca965d1c92a6665849d5dd2133d3961120549c7/PencilDrawing.m) · [HLSL 片元导数](https://learn.microsoft.com/en-us/windows/win32/direct3dhlsl/dx-graphics-hlsl-fwidth)

## 让所有 Pass 画出同一表面

1. 通过管线的法线和切线变换函数建立切线基。法线按逆转置变换，副切线符号考虑切线手性和对象镜像缩放，插值后按需要归一化。法线贴图按目标项目的 Normal Map 约定导入和解包。测试同一件模型的正负缩放、非均匀缩放和 UV 镜像，在固定侧光下读回法线方向。 [切线空间法线转世界空间示例](https://github.com/candycat1992/Unity_Shaders_Book/blob/6b990d0a29f4dcd33de7ae5b27fa436682e5ee04/Assets/Shaders/Chapter7/Chapter7-NormalMapWorldSpace.shader)
2. 有顶点摆动、溶解或镂空时，让实际参与的颜色、阴影、深度、深度法线和轮廓 Pass 消费相同的变形函数与裁剪规则。需要时检查运动向量 Pass 的当前与上一帧状态。逐项打开中间结果，观察投影是否跟随、孔洞是否贯穿、描边是否盖过前景。 [变形与 ShadowCaster 对照](https://github.com/candycat1992/Unity_Shaders_Book/blob/6b990d0a29f4dcd33de7ae5b27fa436682e5ee04/Assets/Shaders/Chapter11/Chapter11-VertexAnimationWIthShadow.shader) · [卡通材质的普通、镂空和透明样例](https://github.com/candycat1992/GetStartedWithShaders/tree/c79d636809671696d010974f9a82b545075d74ce/Assets/StepByStep/3.%20Transparent/Shaders)
3. 让美术动画写材质定义中实际存在且类型相符的属性。颜色、采样纹理和时间进度各自命名，运行时用项目已有的实例参数写入点。用两件共享材质的目标验证单个对象改色或换图，退出重入后比对默认值和批次。 [样例材质动画调用点](https://github.com/candycat1992/GetStartedWithShaders/blob/c79d636809671696d010974f9a82b545075d74ce/Assets/StepByStep/5.%20Animation/Scripts/Animation_ShirtLED.cs) · [Revolution 材质所有权](shader-and-material.md#材质装配与所有权)
