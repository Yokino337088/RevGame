# 体积雾、云与重投影

## 先决定哪些体积信息会改变画面

- 固定镜头只需色层、漂浮雾带或局部遮罩时，先用背景层、序列帧或按高度与距离变化的雾对照。保留角色和关键提示的辨识度。RevGame 序章棋盘已有局部星雾与参数，可以从真实棋格、前景和 Boss 提示检查遮挡。 [RevGame 棋盘及背景索引](revgame-catalog.md)
- 要表现移动镜头穿过雾、局部光束和真实遮挡时，先用有限球体、盒体或灯光锥体的 ray march。HDRP 优先用项目现有 Fog、Local Volumetric Fog 和灯光设置。在 URP 或 Built-in 自定义时按活动管线接入深度、灯光、阴影和合成事件。 [HDRP 局部雾工作流](https://github.com/Unity-Technologies/Graphics/blob/09e812d2cbd497aa507fe67c07319cd9e384388c/Packages/com.unity.render-pipelines.high-definition/Documentation~/create-a-local-fog-effect.md)
- 多光、多体积或重复采样的成本较高时，可以比较沿相机视锥划分 3D 网格的 froxel 方法。先在网格写密度与光照，再沿深度积分，最终在像素深度查询。按分辨率、切片数、历史缓冲和无效区域分别量资源成本。 [HDRP 体积光积分与历史采样](https://github.com/Unity-Technologies/Graphics/blob/09e812d2cbd497aa507fe67c07319cd9e384388c/Packages/com.unity.render-pipelines.high-definition/Runtime/Lighting/VolumetricLighting/VolumetricLighting.compute) · [URP froxel 计算样例](https://github.com/phlippos/unity-urp-volumetric-fog/blob/4a43b4532652dc140f8515fc954b0e3653556def/Assets/VolumetricFog/Shaders/VolumetricFogFroxel.compute)

## 从积分区间到合成

1. 先计算射线进入、离开体积的距离，再用不透明场景深度缩短终点。若用单位射线方向步进，把场景深度换为同一射线上的距离，尤其要检查透视画面角部。正交相机各像素射线的起点不同。验证相机进入体积、近平面穿体积、天空和遮挡物边缘，画出积分的起终点、有效步数与深度裁切。 [Clouds 的盒体相交、采样与遮挡](https://github.com/SebLague/Clouds/blob/fcc997c40d36c7bedf95a294cd2136b8c5127009/Assets/Scripts/Clouds/Shaders/Clouds.shader)
2. 密度、消光、颜色、光照与方向性先分开观察。均匀介质一段长度 `ds` 的透射率为 `exp(-sigmaT * ds)`，其中 `sigmaT` 是同距离单位的消光系数。前向积累散射光并保留透射率 `T`，在线性颜色空间按 `散射光 + T × 背景颜色` 合成。用均匀雾验证相同总长度在调步数后亮度基本一致，再加噪声、阴影和方向性。云的整体形状、边界细节和沿光线积累的自遮挡可逐项开启。 [Clouds 的密度和光线步进](https://github.com/SebLague/Clouds/blob/fcc997c40d36c7bedf95a294cd2136b8c5127009/Assets/Scripts/Clouds/Shaders/Clouds.shader)
3. 用全分辨率参考帧找画面基线。降到半或四分之一分辨率时，用低分辨率雾值及对应深度做边缘感知上采样。以近墙挡远雾、细前景和斜地面检查漏雾。记录步数、每步光照或阴影采样、效果覆盖、临时纹理和各 Pass 的目标 GPU 耗时。透明物按自身实际渲染顺序与雾的合成策略单独对照。 [SlightlyMad 的低分辨率深度、模糊和合成入口](https://github.com/SlightlyMad/VolumetricLights/blob/d20b6f9a47ae857e1d313b147db2df3ef44b9196/Assets/Scripts/VolumetricLightRenderer.cs)

## 用动态场景验证历史重投影

- 只有步进噪点或低分辨率稳定性确实需要历史时才加入时间累积。历史颜色、深度、相机矩阵和有效标志由每台相机拥有。相机正常移动时，比较历史深度与当前世界锚点在上一相机中的眼空间深度。重投影越出上一帧范围或深度不匹配时逐像素拒绝历史。切镜或投影模式、纹理规格变化导致历史失效时重置整份历史。雾是沿射线积累的，表面重投影成功后还要用动光、风动和摄像机移动检查体积拖影。 [URP 体积雾的历史与深度处理](https://github.com/phlippos/unity-urp-volumetric-fog/blob/4a43b4532652dc140f8515fc954b0e3653556def/Assets/VolumetricFog/Shaders/VolumetricFogCommon.hlsl)
- 用不移动参考、缓慢移动和快速切镜组成最小样本。分别比较上一帧接受区域、历史拒绝区域和合成帧。自动化时可在已知距离的背景与遮挡边缘断言透射率、深度变化和重入后的第一帧。平台降级比较更少灯光、更低采样、简单高度雾或预制效果，按玩家能否读清画面选择。 [URP 体积雾的 GPU 读回回归用例](https://github.com/phlippos/unity-urp-volumetric-fog/blob/4a43b4532652dc140f8515fc954b0e3653556def/Assets/VolumetricFog/Tests/README.md)
