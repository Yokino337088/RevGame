# 相机空间与程序化效果

## 迁移相机效果先确定输入和执行时机

把旧示例拆成两部分。Shader 计算描述输入如何变成像素，宿主描述在哪台相机的哪个渲染阶段绑定输入和输出。先写明效果作用于对象、固定区域还是相机全屏。需要相机数据时，明确读取不透明场景、含透明物的颜色还是调色后的结果，决定后续 UI 是否参与。 [旧版多 Pass 高斯模糊](https://github.com/candycat1992/Unity_Shaders_Book/blob/6b990d0a29f4dcd33de7ae5b27fa436682e5ee04/Assets/Scripts/Chapter12/GaussianBlur.cs)

| 目标管线 | 对照入口 |
|---|---|
| Built-in | 旧样例的 `OnRenderImage`、`Graphics.Blit`、`GrabPass` 和深度纹理属于当时的相机流程。用 Frame Debugger 对照真正的拷贝次数和执行阶段，再决定用项目的相机回调、命令缓冲或局部材质 |
| URP | 查安装版本、Renderer 类型和管线模式。可复用已有 Volume 后处理、Renderer Feature 或自定义 Pass。使用 Unity 6 URP Render Graph 时，显式声明颜色、深度、法线的读写和输出，确认源纹理在该事件可用。若需要修改相机颜色，先写独立目标，按当前 URP 的资源约定交给下游。 [Unity URP Render Graph Blit](https://docs.unity3d.com/6000.0/Documentation/Manual/urp/render-graph-blit.html) |
| HDRP | 核对项目现有 Custom Pass 或 Custom Post Process 的注入点、可读颜色与深度缓冲、HDR 输出阶段和相机过滤方式 |

记每张 RT 的尺寸来源、格式、是否带 MSAA、颜色编码、清屏值、产生者、消费者和寿命。同一次普通 Blit 使用不同读写纹理。比如模糊可先降低分辨率，再用水平方向、垂直方向两个 Pass，输出像素偏移由各自源纹理的 texel 尺寸决定。固定画面比较 1:1 边缘和锐度，再按目标分辨率测所有拷贝、模糊 Pass 的 GPU 成本与 RT 峰值。加上相机叠加、渲染比例切换、窗口变化和退出重进，确认只对预期相机执行。

### 深度重建与屏幕边缘

1. 在 Frame Debugger 确认深度或深度法线来自哪些物体与 Pass。单独输出线性眼空间深度，再输出法线、选区和最终合成。透明体、镂空、顶点偏移或分相机渲染都可能让颜色与深度覆盖不同，缺失处沿实际深度生产路径追查。 [深度与法线边缘示例](https://github.com/candycat1992/Unity_Shaders_Book/blob/6b990d0a29f4dcd33de7ae5b27fa436682e5ee04/Assets/Shaders/Chapter13/Chapter13-EdgeDetectNormalAndDepth.shader) · [NPR 铅笔轮廓](https://github.com/candycat1992/NPR_Lab/blob/df493d15ff2e1e34ddf179f98caf8cf81e21d9d3/Assets/Shaders/PencilContour.shader)
2. 交界淡化用同一眼空间单位比较场景深度和当前片元深度。重建世界坐标使用当前管线的逆视投影与深度辅助函数，核对 reversed Z、NDC 深度范围、RenderTexture UV 翻转、实际渲染尺寸和无几何的远平面像素。有运动历史时，明确上一帧矩阵的相机所有者并在切镜或重建时重置。 [旧版深度运动模糊](https://github.com/candycat1992/Unity_Shaders_Book/blob/6b990d0a29f4dcd33de7ae5b27fa436682e5ee04/Assets/Shaders/Chapter13/Chapter13-MotionBlurWithDepthTexture.shader) · [Unity URP 世界坐标重建](https://docs.unity3d.com/6000.0/Documentation/Manual/urp/writing-shaders-urp-reconstruct-world-position.html)
3. 深度边缘与法线边缘分别调阈值。取样半径用像素或 RT texel 定义，保留远近同物、相交平面和只有法线折角的对照，覆盖透视与正交投影。看纯中间输出，再叠到真实背景判断穿帮和闪烁。

## 程序化图形与序列帧

- 把 Shadertoy 的分辨率、采样通道、时间和指针拆成明确输入。相机效果使用实际颜色目标的像素尺寸，局部 Sprite 或 UI 使用自身区域的坐标与宽高比，图集 UV 只负责对应图块采样。时间写明缩放、暂停、是否重置，指针从项目输入路由换算到同一坐标系。先输出 UV 网格、圆或线段，验证旋转、非方形、安全区与 resize，再接噪声、遮罩和业务入口。 [Shadertoy_Lab 线段样例](https://github.com/candycat1992/Shadertoy_Lab/blob/1ffc021aacb7b3b19fad18a89f294a3344171fc0/Assets/Shaders/AntiAliasLine.shader) · [输入绑定](https://github.com/candycat1992/Shadertoy_Lab/blob/1ffc021aacb7b3b19fad18a89f294a3344171fc0/Assets/Scripts/ShaderToyHelper.cs)
- 圆、线段和环先在比例正确的空间求连续距离，再用片元导数控制边缘覆盖。用固定时间检查图形落点，连拍检查边缘移动。RevGame 的棋盘预警按格域核对安全边缘和读图结果，玩法覆盖用业务状态断言。 [RevGame 战斗 Shader 索引](revgame-catalog.md)
- 一套烟雾帧可存灰度光照和原始 Alpha，以光照或 Alpha 为 Ramp 横轴、粒子寿命为纵轴，分开驱动颜色与覆盖。先比较单帧播放和相邻帧淡入。只有淡入出现明显重影且表现值得额外开销时，再测试用逐帧运动向量偏移前后帧采样。向量贴图按线性数据导入，明确正负编码、Y 方向、单位与每帧边界。检查移出帧格、Atlas 留边、循环首尾、快慢速和多粒子覆盖。 [作者的烟雾材质实验](https://github.com/candycat1992/candycat1992.github.io/blob/0641a6eba66ed12d1f254c2ae1e5b91332c744e4/_posts/2017-07-14-particle-material.md)

## 什么时候用实时二维流体

只需表演固定流向、波纹或烟雾时，先用区域遮罩、UV 扰动、流向图或序列帧做同效果对照。确需交互力和障碍影响时再用状态模拟。2DFluidSim 将速度、压力、显色密度或颜色及障碍分开，并且可以直接查看场。 [流体求解器](https://github.com/candycat1992/2DFluidSim/blob/a4e533071126dab1d54085e321719d118896c480/Assets/2DFluidSim/Scripts/FluidSolver.cs) · [流体显示](https://github.com/candycat1992/2DFluidSim/blob/a4e533071126dab1d54085e321719d118896c480/Assets/2DFluidSim/Scripts/FluidDrawer.cs)

1. 列每步输入输出，用两张纹理交替读写状态。按需求观察外力、速度平流、求散度、压力迭代与减压力梯度，再查密度随速度的输运。记录模拟格尺寸、时间步和每步压力迭代次数。不同阶段分开抓速度、散度、压力和密度，确认障碍边界和扩散方向。
2. 将模拟尺寸、每秒步数及每步迭代作为独立预算。固定步长并限制追帧子步，规格变化时重建场，清零或重建前后状态。设备上核对所选 RT 格式实际支持的渲染、采样和过滤能力。用暂停、失焦恢复、连续输入与离场重入检验状态清理。低档可使用降分辨率、降更新频率或预制效果，并在同场景验证构图和交互反馈。
