# 地表分层与三平面投影

## 先确定位置、控制图与表面数据

| 场景 | 选择与验证 |
|---|---|
| 拼接地表、墙角和岩壁希望纹理连续 | 先确定世界或分块共享坐标及纹理米制尺度。查相邻块、负坐标和远离原点时的精度。地面可从平面投影开始，陡坡明显拉伸时再增加侧向或三平面投影。 |
| 道具会移动、旋转或被实例化 | 手工 UV、对象空间或随实例移动的局部参考点都可使用。移动与旋转试件，检查纹样跟随对象，按美术约定决定非均匀缩放是否拉伸花纹。 |
| 地表有泥、碎石、草、积雪等多层 | 分开画控制图、按坡度／高度的自动选择和纹理自身的微观高度。控制图的连续权重按数据采样，离散材质 ID 先分别解码后混合对应表面。保留人工覆盖入口。Terrain3D 用底层 ID、覆盖层 ID、权重加高度信息描述混合。 [Terrain3D 绘制和调试视图](https://github.com/TokisanGames/Terrain3D/blob/69699ff0e3b629230dd1a0d7e6e7dda84cca2d26/doc/docs/texture_painting.md) · [坡度自动混合](https://github.com/TokisanGames/Terrain3D/blob/69699ff0e3b629230dd1a0d7e6e7dda84cca2d26/src/shaders/auto_shader.glsl) |

## 让三平面与材质分层保持一致

1. 用未扰动的几何法线决定三轴权重，取绝对分量、按所需锐度处理再归一化。把共同空间的位置投到三个平面。先用彩色网格标出各轴和正负面，再逐项接颜色、遮罩和法线。三平面法线要按各轴的投影方向和镜像符号重定向到同一空间，再按权重合成与归一化。用平坦法线验证混合结果仍沿几何法线，用斜光检查球面和负轴是否翻向。 [Ben Golus 的三平面法线重定向](https://github.com/bgolus/Normal-Mapping-for-a-Triplanar-Shader/blob/a3571bf5f6e857e85c2f37875e79568282277de8/TriplanarRNM.shader) · [Unity Shader Graph Triplanar 节点](https://github.com/Unity-Technologies/Graphics/blob/09e812d2cbd497aa507fe67c07319cd9e384388c/Packages/com.unity.shadergraph/Documentation~/Triplanar-Node.md)
2. 底层泥土、碎石等完整表面按覆盖权重切换时，底色、法线与粗糙度使用一致的空间权重。给已有表面叠小尺度法线细节时，按目标管线选择 RNM 或其法线混合方式，核对平坦细节对底法线的影响。高度混合可用各层控制权重与局部高度重新赋权，过渡宽度留正下限，并定义各层权重全空时的默认材料。保持未涂画的层不会因其高度样本较高而突然盖过其它层。 [URP Terrain Splat 与高度权重](https://github.com/Unity-Technologies/Graphics/blob/09e812d2cbd497aa507fe67c07319cd9e384388c/Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitPasses.hlsl)
3. 去平铺先对照低频色调和原纹理。增加按网格随机偏移或旋转时，相关贴图共享 UV 变换，旋转后的切线法线方向也随之变换。在随机块边界如果 UV 跳变，使用连续坐标的导数，经该块缩放与旋转后传给显式梯度采样。测硬接缝、闪烁和错误 Mip，按需增加边界过渡。 [Terrain3D 低频色彩变化](https://github.com/TokisanGames/Terrain3D/blob/69699ff0e3b629230dd1a0d7e6e7dda84cca2d26/src/shaders/macro_variation.glsl) · [去平铺与梯度采样](https://github.com/TokisanGames/Terrain3D/blob/69699ff0e3b629230dd1a0d7e6e7dda84cca2d26/src/shaders/main.glsl)

## 在实际场景验收

用相邻块、岩壁转角和覆盖层边缘做样板。逐项显示材质 ID、输入权重、混合权重、世界法线及采样区域。近看接缝，远看平铺和细节闪烁，慢速推拉观察 Mip 和质量挡变化。多层三平面会叠加各轴、各层与各通道的采样开销。用同一镜头比较主轴投影、三平面和关掉细节层的成本，记录纹理格式、图集或数组归属与目标 GPU 帧耗。固定的 RevGame 棋盘和背景可沿用区域遮罩做层间控制，并核对落子和预警仍可辨识。 [RevGame Shader 索引](revgame-catalog.md) · [材质抗闪烁](material-aliasing-and-taa.md)
