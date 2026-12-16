---
name: revolution-ta
description: 在 Unity 与 Revolution 项目中从零设计和制作角色展示、入场和待机，并按参考移植和验收镜头、灯光、Shader、材质、纹理与渲染特效。涵盖 ShaderLab/HLSL、Shader Graph、风格化与地表分层、校色、法线和 Shader 动效烘焙、贴花与体积、透明合成、图集与距离场、画面闪烁与 TAA、VAT 与 VFX Graph、植被 LOD、GPU 驱动、AB 变体及移动端性能。
---

# Revolution-TA · Unity 技术美术

按需查[大批量绘制、换章背景与真包粉屏](references/practice-presentation.md)。

**本地自动化断言和回归按本轮明确委托执行。** 默认由 GitHub Actions 执行已配置的测试。本技能中的本地测试步骤用于用户委托的范围。 [框架最高开发规范](../revolution-framework/SKILL.md#最高开发规范)

做画面时按实际需求衔接 RevCLI 编辑、资源归属、目标设备和性能预算。阶段选择见 [技能联动表](../revolution-workflow/SKILL.md)。

从玩家看到的画面出发，把美术目标落实到 Shader、材质、纹理、调用者和目标平台。先做出可验证的最小改动，再用正式入口确认画面、资源加载与退出收尾。

1. 读目标项目的 `AGENTS.md` 和相关代码。确认 Unity 版本、实际渲染管线、活动质量档和目标设备图形 API。涉及 AB 时记录 Editor/Player、资源模式及实际主包来源。RevGame 任务先查 [资源与画面实践](../revolution-framework/references/revgame-content.md#资源与包怎么交付) 和命中的 [实际案例](references/revgame-cases.md)。
2. 顺着 `Renderer`、`Graphic` 或自定义绘制入口查材质，核对 Shader 声明、纹理类型、Pass、混合方式、UV 空间、属性设置者和释放方。先找可以复用的正式资产和制作配方。
3. 按需求选下表的一到两个参考。写代码时遵循 [新手注释规范](../revolution-framework/references/code-style.md#3-面向新手的中文注释是交付门禁)，Shader 属性和方法旁写清单位、通道、坐标系、顺序与兼容边界。交付前逐项核对 diff。
4. 使用目标工程真实注册的工具。只读检查先发现 `material.inspect`、`asset.importer`、`atlas.inspect` 等动作。编辑器制作、分包构建和真实 Play 分别沿 [编辑器工作流](../revolution-unity-editor/SKILL.md) 和 [验收工作流](../revolution-ai-automation/SKILL.md) 执行。

| 当前工作 | 读取入口 |
|---|---|
| 设计或复刻角色展示、分镜、过场、灯光、声音与待机 | [角色展示的设计与移植](references/showcase-production.md) |
| 用纯 C# 在 2D／3D 播演出、重绑角色、固定秒数取样 | [ShowTime](../revolution-showtime/SKILL.md) |
| 角色卡片拖动、布光切换、逐帧取样与切镜历史重置 | [ShowTime 单包舞台](../revolution-showtime/references/stage.md) |
| 安装模板、自动生成场景、GM 取样与同机位对拍 | [展示工具的生成与验收](references/showcase-automation.md) |
| C# 按状态改变 Shader 参数、共享材质隔离、对象回池 | [RevShader 参数绑定](../revolution-framework/references/revshader.md) |
| 新增 Shader、调整材质或复用一个视觉效果 | [Shader 与材质制作](references/shader-and-material.md) |
| 卡通光照分带、描边、线框、素描或排线 | [风格化着色](references/stylized-shading.md) |
| 地表与岩壁分层、三平面投影、高度混合或去平铺 | [地表分层与三平面投影](references/layered-surface-materials.md) |
| Shader 或材质离屏预览、导出 PNG、帧事件和单 Pass GPU A/B | [技术美术工作台与自动化](references/editor-tools.md) |
| 从真实帧的绘制事件查 Pass、渲染状态、纹理绑定和 Shader 源码 | [帧调试与 Shader 溯源](references/frame-analysis.md) |
| 高低模法线烘焙、镜像 UV、切线与法线接缝 | [高低模法线烘焙与切线](references/normal-map-baking.md) |
| 美术工具与 Unity 校色、HDRI、色调映射或光照贴图 | [外观校准与光照烘焙](references/lookdev-and-baking.md) |
| 全屏背景或持续 Shader 动效预烘、图集循环、动态光场与折射取样 | [Shader 动效图集烘焙](references/shader-motion-baking.md) |
| 相机后处理、场景深度、程序化图形、烟雾或流体 | [相机空间与程序化效果](references/camera-and-procedural-effects.md) |
| 远处高光闪烁、特效爬边、TAA 拖影或运动向量错位 | [材质抗闪烁与时间抗锯齿](references/material-aliasing-and-taa.md) |
| 相交透明网格、粒子层叠或评估 OIT | [透明合成与 OIT](references/transparency-and-oit.md) |
| 地面标记、贴合网格、投影贴花或接收面串色 | [网格贴花与屏幕空间投影](references/decals-and-surface-projection.md) |
| 局部雾、体积光、云层、低分辨率漏雾或历史拖影 | [体积雾、云与重投影](references/volumetric-effects.md) |
| 顶点动画烘焙、大量同类动画、角色表面发射粒子 | [VAT 与蒙皮表面特效](references/vertex-animation-and-mesh-vfx.md) |
| 距离场图标、缩小后镂空消失、压缩后遮罩串色 | [距离场与纹理处理](references/distance-fields-and-texture-processing.md) |
| 植被风动、远景网格 LOD 或多视角替身 | [植被与远景 LOD](references/vegetation-and-impostors.md) |
| 实例提交瓶颈、BRG、间接绘制、Hi-Z 遮挡或可见列表 | [实例提交与 GPU 遮挡裁剪](references/gpu-driven-rendering.md) |
| 密集透明对象改网格提交、跨平台保持动画和原画，或图集换页后背景异常 | [增量渲染与同画质对照](../revolution-performance/references/incremental-rendering.md)。以实际图集页、UV、混合顺序和稳定画面区域验收 |
| 贴图通道打包、材质面板、预览与批量导入 | [材质与贴图制作工具](references/material-authoring-tools.md) |
| RevGame 开发，查资产目录、真实消费者、图集与 AB 归属 | [RevGame 接入与交付](references/revgame-integration.md) |
| 找 RevGame 现有 Shader、关键参数和制作位置 | [RevGame Shader 全量索引](references/revgame-catalog.md) |
| 粉屏、白图、UV 串图、透明排序、漏变体或掉帧 | [诊断和画面验收](references/diagnosis-and-verification.md) |
| 复用已验证的解决办法或核对历史数据的适用范围 | [RevGame 案例](references/revgame-cases.md) |
| 查 Unity 开源项目的实现结构或跨管线迁移线索 | [GitHub 项目实践](references/open-source-patterns.md) |

- **材质是可交付资产。** 通过项目制作入口保存正式材质、Shader 引用和纹理设置。运行时只在当前渲染器或面板拥有的对象上改需要变化的参数。保存、移动和生成时遵循项目资产与 GUID 规则。
- **按实际用途选渲染路径。** Shader Graph 或手写 ShaderLab 都要对上实际管线与 Pass。临时遮罩、预览材质、画面渲染与玩法状态各有所有者。变体、排序与性能以目标环境的实测为准。
- **保住画面和资源寿命。** 对照同一姿势、镜头、分辨率和负载。检查首次落屏、半透明边缘、真实图集或材质绑定、暂停或切场回收。在 Editor 看到画面后，按需求复测目标 AB 或设备。

RevGame 的 Shader 名、材质目录、分包和预览入口是已核对的项目实践。其它项目沿用本 Skill 的判断步骤，通过所在仓库规则确定资源根、图形管线和可用命令。
