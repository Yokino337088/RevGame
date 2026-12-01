# 材质与贴图制作工具

## 通道打包先以消费者为准

MATmaker 让不同管线的材质接入代码在统一的纹理预览上选择实际的属性与通道，保存端按材质用途配置。借鉴这一分工时，从目标 Shader 的采样与消费代码出发，写清每个输出通道、输入贴图及其分量、正反方向、线性或 sRGB、空值和目标尺寸。记录尺寸不匹配时如何重采样，遮罩边缘与法线数据按各自语义处理。 [材质属性适配](https://github.com/jastrz/MATmaker/blob/d9b4e7714b288aa130715721609e5b5b1d7b23b3/Scripts/Editor/Utility/MaterialSetter.cs) · [通道合成入口](https://github.com/jastrz/MATmaker/blob/d9b4e7714b288aa130715721609e5b5b1d7b23b3/Scripts/Editor/Utility/TextureManager.cs)

1. 选项目已有材质和一组合法贴图作基线。在工具内先给各通道输入明显不同的常量，再用渐变、黑白掩码和缺图复测。逐通道预览并在实际 Shader 读回，确认填充值、反转、Alpha 保留和压缩后是否仍能分辨。模型会复用同一贴图时，沿正式路径复用现有资产。 [纹理格式与通道验收](distance-fields-and-texture-processing.md)
2. 用临时材质、独立预览对象或受控的材质覆盖观察最终表现。保留原始绑定，在关闭、切换目标、异常和脚本重载时恢复，并释放临时纹理和 RT。MATmaker 提供恢复原材质的入口，其说明也记录了域重载后保留预览的情形。把这个情形纳入工具回归。 [预览与恢复源码](https://github.com/jastrz/MATmaker/blob/d9b4e7714b288aa130715721609e5b5b1d7b23b3/Scripts/Editor/Base/Preview.cs) · [MATmaker 的已知问题](https://github.com/jastrz/MATmaker/blob/d9b4e7714b288aa130715721609e5b5b1d7b23b3/README.md)
3. 保存时明确是创建还是更新正式资产。优先沿现有项目入口更新受影响的资产与导入设置，保留 GUID 和使用处；输入未变化时，同参数重跑应得到相同相关设置与引用。批量处理先展示受影响对象和将改的字段，写后再读回通道、材质引用和目标平台覆盖。按项目验证 AssetDatabase、图集归属和真实 AB。

## 材质面板、预设和批量迁移共用规则

- 美术看到的是语义选项，例如不透明、镂空、透明或阴影开关。工具内部从这些选项推导实际的 Queue、RenderType、混合因子、ZWrite、关键词和启用的 Pass。对面板编辑、批量迁移或更换 Shader 使用同一套相容性规则。运行时若有模式切换，也要与保存态采用一致的属性和关键词约定。 [URP BaseShaderGUI 的材质同步](https://github.com/Unity-Technologies/Graphics/blob/09e812d2cbd497aa507fe67c07319cd9e384388c/Packages/com.unity.render-pipelines.universal/Editor/ShaderGUI/BaseShaderGUI.cs)
- 迁移一个材质前记录 Shader、引用、Queue 覆盖和美术刻意保留的参数。给不透明、Alpha Clip 和半透明材料各选一个样本，检查多选和撤销，保存并重开确认可重复。运行时变体还要走目标构建和普通玩家入口。 [Revolution 材质装配](shader-and-material.md#材质装配与所有权)
- 对纹理导入使用按用途的项目 Preset 或导入规则。若规则读取外部 Preset、配置、目录或平台，在所用 Unity 版本的导入机制中声明有效依赖，验证升级规则、移动源文件和撤销覆盖时能得到正确产物。分别跑干净导入和有缓存重导入，比较实际导入属性和 Player/AB 采样，报告真实差异。 [Unity 按目录应用 Preset 的示例](https://docs.unity3d.com/2023.2/Documentation/Manual/DefaultPresetsByFolder.html)
