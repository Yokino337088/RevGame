# 距离场与纹理处理

## 距离场图标、锐角和描边

单通道 SDF 适合平滑轮廓与简单描边。矢量图标在放大后需要保留尖角时，先用带孔洞、尖角和细线的原图比较 MSDF。MSDF 将有方向的轮廓距离编码在 RGB，在片元取三个通道的中值。MTSDF 还在 Alpha 里保存单通道真实距离，适合另取距离做软阴影或宽光晕。项目已有 TMP 字库与排版流程时沿用其资产。 [msdfgen 的编码及使用示例](https://github.com/Chlumsky/msdfgen/blob/ec84cd53590bb114c5a7fa4fe7be5adafec6276a/README.md) · [边缘着色实现](https://github.com/Chlumsky/msdfgen/blob/ec84cd53590bb114c5a7fa4fe7be5adafec6276a/core/edge-coloring.cpp)

1. 记录生成模式、原始矢量尺度、距离范围 `pxRange`、零距离编码、原点 Y 方向、图块坐标和留边。对称距离范围通常以 `0.5` 为边界，非对称范围按编码端点计算零点。图块的 atlas bounds 与布局的 plane bounds 各自使用。MSDF 图按数据纹理导入，关闭 sRGB 与按透明色扩边的处理。 [msdf-atlas-gen 元数据导出](https://github.com/Chlumsky/msdf-atlas-gen/blob/6148900d59423059bafde2f51a0cb303184404bd/msdf-atlas-gen/json-export.cpp)
2. 将纹理空间的距离范围换算到输出像素。轴向均匀的 UI 缩放可预计算，透视或非均匀缩放可在片元使用实际 atlas UV 的导数和贴图 texel 尺寸。描边按美术约定用屏幕像素或随控件缩放的单位。边缘范围达到编码极限时，调整源距离范围、图块留边或效果宽度。
3. 用真实尺寸、Canvas 缩放、放大、亚像素位移和目标压缩比较细线、尖角、孔洞及彩边。先用线性无压缩基线判断错误是否来自编码，再加图集、Mip、滤波与压缩。图块边缘一起看邻图串色、负空间和 Mask 行为。 [RevGame 的图集接入](revgame-integration.md)

## 镂空覆盖、透明软边与压缩

| 问题 | 先比较哪一层 |
|---|---|
| 远处叶片、草卡或镂空图案变稀 | 固定同一视角观察 Mip 与实际 Alpha Clip 阈值，统计通过裁剪的像素。对使用 Alpha Test 的贴图，按材质 cutoff 测覆盖率保留的 Mip 是否改善。材质变体阈值不同就各自检查。 [DirectXTex 调整 Mip Alpha 覆盖率](https://github.com/microsoft/DirectXTex/blob/a8e5dbf42909aeeb9fcf9c2ae399ae3c06737379/Texconv/texconv.cpp) · [Unity mipMapsPreserveCoverage](https://docs.unity3d.com/2022.3/Documentation/ScriptReference/TextureImporter-mipMapsPreserveCoverage.html) |
| 黑边、白边或透明轮廓发色 | 分开检查原图透明 texel 的 RGB、图块 padding、Mip 滤波和混合约定。直通色可用合适的边缘颜色扩张，采用预乘路径时核对 RGB 预乘的时机和混合因子。用亮、暗和彩色背景放大边缘。距离场或通道遮罩的 Alpha 是数据时保留其原值与各通道语义。 [Unity TextureImporterSettings](https://docs.unity3d.com/2022.3/Documentation/ScriptReference/TextureImporterSettings.html) |
| ASTC 后法线起块、低灰遮罩丢层或 RGB 各通道串扰 | 先对比无压缩与一档保守压缩，让 Shader 分通道输出，并用光照或动画还原实际影响。区分颜色、法线、距离场和互不相关的打包遮罩，核对采样 swizzle、sRGB、块大小及设备格式回退。按纹理用途选质量，必要时拆开容易受损的通道。 [Arm ASTC 编码与通道映射](https://github.com/ARM-software/astc-encoder/blob/96d2bdd1b9539d5bbc9eaa1bc216e052e865a136/Docs/Encoding.md) |

ASTC 二维每块 16 字节，第一级数据量可估为 `ceil(width / blockWidth) × ceil(height / blockHeight) × 16`，有 Mip 时逐级相加。实际 AB 字节、平台运行中的格式和驻留量分别取证。导入面板上的格式只是设置，目标 Player 实际解码、图集页、纹理内存及图像才是结果。 [Arm ASTC 数据布局](https://github.com/ARM-software/astc-encoder/blob/96d2bdd1b9539d5bbc9eaa1bc216e052e865a136/Docs/FileFormat.md) · [Revolution 画面和性能验收](diagnosis-and-verification.md#性能与验收样本)
