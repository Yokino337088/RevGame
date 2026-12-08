// 死亡沼泽：借用湖泊的双相流动采样，以缓慢回旋、厚泥褶皱、鼓泡和腐败毒瘴表达高黏度。
// 保留两路原画回流、九处鼓泡和湿泥反光。毒气共用一次噪声采样，少数气团沿外侧泡口升起。
Shader "RevGame/Background/Chapter04_Swamp"
{
    Properties
    {
        [PerRendererData] _MainTex ("精灵贴图", 2D) = "white" {}
        _ChapterTex ("第四章 · 死亡沼泽原画", 2D) = "white" {}
        _FlowNoise ("周期腐雾噪声（线性数据）", 2D) = "gray" {}
        [HideInInspector] _UseFlowNoise ("噪声数据已绑定", Float) = 0
        _ArtUVRect ("原画有效UV（去透明留边）", Vector) = (0,0.007751938,1,0.99224806)
        _Strength ("死亡沼泽总强度", Range(0,1)) = 0.95
        _Speed ("厚泥回流与毒气速度", Range(0,2)) = 0.72
        _Distortion ("液面褶皱折射（UV）", Range(0,0.04)) = 0.018
        _FlowDistance ("黏稠回流幅度（UV）", Range(0,0.15)) = 0.085
        _Glow ("湿润油膜反光", Range(0,1.5)) = 1.05
        _Particles ("腐泡与排气口密度", Range(0,1)) = 0.65
        _Viscosity ("厚泥褶皱强度", Range(0.3,2)) = 1.65
        _BubbleSize ("腐泡最大半径（格内）", Range(0.06,0.3)) = 0.24
        _BubbleStrength ("鼓泡与破裂强度", Range(0,2)) = 1.3
        _MudDepth ("褶皱与泡坑深度", Range(0,0.6)) = 0.32
        _GasStrength ("毒雾混合强度", Range(0,2)) = 0.84
        _GasHeight ("毒气升腾高度（画面比例）", Range(0.02,0.3)) = 0.18
        _GasColor ("黄绿腐败毒气", Color) = (0.52,0.65,0.16,1)
        _WaterRegion ("泥面区域 xy起点 zw尺寸", Vector) = (0,0,1,1)
        _Tint ("原画色调", Color) = (1,1,1,1)
        _Accent ("暗金湿泥反光", Color) = (0.78,0.66,0.28,1)
        _Secondary ("腐绿油膜", Color) = (0.32,0.48,0.10,1)
        _BoardProtection ("棋盘可读性保护", Range(0,1)) = 0.72
        [HideInInspector] _BoardRect ("棋盘区域", Vector) = (0,0,0,0)
        [HideInInspector] _Aspect ("原画比例", Float) = 1.777778
        [HideInInspector] _EffectTime ("场景时钟", Float) = -1
        [HideInInspector] _PreviewTime ("测试时钟", Float) = -1
        [HideInInspector] _Transition ("入场进度", Float) = 1
        [HideInInspector] _MotionBake ("安卓世界背景动效图集", 2D) = "black" {}
        [HideInInspector] _MotionBakeSpeed ("烘焙时的材质速度", Float) = 1
        [PerRendererData] [HideInInspector] _MotionBakeEnabled ("世界背景启用预烘焙", Float) = 0
        [PerRendererData] [HideInInspector] _SwampVertexFlow ("世界 Sprite 的细分流场", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Opaque" "CanUseSpriteAtlas"="False" }
        Cull Off ZWrite Off ZTest LEqual Blend Off
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex SwampVert
            #pragma fragment SwampFrag
            #include "ChapterBackgroundCommon.cginc"
            #include "ChapterBakedMotion.cginc"
            float _Viscosity, _BubbleSize, _BubbleStrength, _MudDepth, _FlowDistance, _GasStrength, _GasHeight;
            float4 _WaterRegion, _ArtUVRect, _GasColor;
            // GPU专用周期噪声数据纹理，随第四章AB加载；不是Sprite，不进入图集，不新增全屏绘制层。
            sampler2D _FlowNoise;
            // 材质构建入口绑定贴图后设1；0保持旧算法回退。这是美术资源就绪标志，不影响战斗规则。
            float _UseFlowNoise;
            // 只有铺有细分网格的世界 Sprite 设为 1。剧情矩形及旧渲染入口沿用逐像素流场。
            float _SwampVertexFlow;

            // 平滑流场只需两路插值。原画坐标与屏幕坐标仍用 float，供纹理导数和棋盘保护使用。
            struct SwampVaryings
            {
                // 相机裁剪空间位置，用于原有遮挡测试。
                float4 position : SV_POSITION;
                // 未扭曲的整张原画坐标，供稳定的纹理导数和泥面区域测试。
                float2 uv : TEXCOORD0;
                // 投影到屏幕后的坐标，供棋盘可读性保护。
                float4 screen : TEXCOORD1;
                // SpriteRenderer 或剧情 UI 提交的顶点色。
                fixed4 color : COLOR;
                // 两个方向的平滑水流，按当前 Sprite 的三角形插值。
                half2 current : TEXCOORD2;
            };

            // 独立小纹理将周期噪声插值交给GPU采样；无纹理旧AB保留原hash函数作为可见失败回退。
            float SwampNoise(float2 p)
            {
                // 把反复算hash/插值的噪声换成现有数据采样。p/64是周期映射，纹理Repeat在导入配方中保证。
                // 该噪声是固定种子生成的另一种近似场，外观存在细微差别；不能承诺像素相同或目标GPU提升百分比。
                float noise;
                [branch] if (_UseFlowNoise > 0.5)
                {
                    noise = tex2D(_FlowNoise, p / 64.0).r;
                }
                else
                {
                    noise = ChapterNoise(p);
                }
                return noise;
            }

            // 衰减让漩涡只拖拽附近泥水；反向回旋避免整张原画匀速平移。
            float2 SwampVortex(float2 p, float2 center, float spin)
            {
                float2 d = p - center;
                return float2(-d.y, d.x) * exp(-dot(d, d) * 5.5) * spin;
            }

            // 大范围的回旋水流。世界 Sprite 每个网格角计算一次；没有细分的入口直接在片元采样。
            float2 SwampCurrent(float2 p, float time)
            {
                float2 q = p * 3.0;
                q += float2(sin(q.y * 1.7 + time * 0.28), cos(q.x * 1.4 - time * 0.21)) * 0.65;
                float2 drift = float2(sin(q.y + time * 0.23), cos(q.x - time * 0.17)) * 0.28;
                return drift + SwampVortex(p, float2(-0.48, 0.16), 2.8) + SwampVortex(p, float2(0.48, -0.20), -2.5);
            }

            // 沿用章节顶点变换，再为世界网格补上平滑水流。格点之间由 GPU 按三角形插值。
            SwampVaryings SwampVert(ChapterVertex input)
            {
                ChapterFragment chapter = ChapterVert(input);
                SwampVaryings output;
                output.position = chapter.position;
                output.uv = chapter.uv;
                output.screen = chapter.screen;
                output.color = chapter.color;
                output.current = 0;
                [branch] if (_SwampVertexFlow > 0.5 && _MotionBakeEnabled <= 0.5)
                {
                    output.current = SwampCurrent(ChapterPlane(input.uv), ChapterClock());
                }
                return output;
            }

            // 泥面上的气泡在连续平面坐标错峰鼓起和破裂，返回泡膜光、泡坑、余波。
            // 毒雾单独绘制之后，只有接近泡口的像素需要开方、算泡膜和余波。
            float3 SwampBubble(float2 p, float2 center, float time, float seed)
            {
                float2 d = (p - center) * float2(1.0, 1.45);
                float radiusSquared = dot(d, d);
                float3 bubble = 0;
                // 泡膜最大半径 0.069，破裂余波再外扩 0.085。留到 0.20 时两者的尾部已低于 8 位颜色一阶。
                [branch] if (seed <= _Particles && radiusSquared <= 0.20 * 0.20)
                {
                    float age = frac(time * 0.14 + seed);
                    float grow = smoothstep(0.0, 0.62, age);
                    float alive = smoothstep(0.0, 0.10, age) * (1.0 - smoothstep(0.60, 0.70, age));
                    float burstLife = smoothstep(0.62, 0.70, age) * (1.0 - smoothstep(0.74, 1.0, age));
                    float radius = sqrt(max(radiusSquared, 0.000001));
                    float size = 0.009 + grow * _BubbleSize * 0.20;

                    // 同一泡口的生命周期在整个绘制内一致。保留淡入淡出，只跳过权重恰好为零的阶段。
                    [branch] if (alive > 0.0)
                    {
                        float edge = exp(-abs(radius - size) * 290.0);
                        float lighting = saturate(dot(d / radius, float2(-0.6, 0.8)) * 0.5 + 0.5);
                        float2 capDelta = d - float2(-size * 0.32, size * 0.36);
                        float cap = exp(-dot(capDelta, capDelta) / max(size * size * 0.12, 0.00001));
                        bubble.x = (edge * (0.08 + lighting * 0.65) + cap * 0.32) * alive;
                        bubble.y = (1.0 - smoothstep(size * 0.4, size, radius)) * alive;
                    }

                    [branch] if (burstLife > 0.0)
                    {
                        float burstAge = saturate((age - 0.63) / 0.37);
                        bubble.z = exp(-abs(radius - size - burstAge * 0.085) * 230.0) * burstLife;
                    }
                }
                return bubble;
            }

            // 三个外侧泡口沿用原有的错峰时钟。气团边缘为有限范围的椭圆羽化，共用低雾的噪声取样。
            float SwampWisp(float2 p, float2 vent, float time, float seed, float fog)
            {
                float age = frac(time * 0.14 + seed);
                float wisp = 0.0;
                [branch] if (seed <= _Particles && age > 0.48)
                {
                    // _GasHeight 按画面高度计，随气团上升放大轮廓，横向只加少量卷曲。
                    float rise = (age - 0.48) / 0.52;
                    float2 center = vent + float2((fog - 0.5) * rise * 0.05, rise * _GasHeight);
                    float2 ellipse = (p - center) * float2(16.0, 12.0) * lerp(1.25, 0.55, rise);
                    float edge = saturate(1.0 - dot(ellipse, ellipse));
                    float life = smoothstep(0.48, 0.65, age) * (1.0 - smoothstep(0.80, 1.0, age));
                    wisp = edge * edge * life;
                }
                return wisp;
            }

            // 细泥纹、高光、原画和雾保留逐像素精度，只复用可平滑插值的大范围水流。
            fixed4 SwampFrag(SwampVaryings input) : SV_Target
            {
                ChapterFragment chapter;
                chapter.position = input.position;
                chapter.uv = input.uv;
                chapter.screen = input.screen;
                chapter.color = input.color;
                // 预烘路径在水流、排气口和雾的逐像素计算之前返回。
                [branch] if (_MotionBakeEnabled > 0.5)
                {
                    return ChapterBakedMotion(chapter, _ArtUVRect, 1.5);
                }
                float2 uv = input.uv;
                float2 p = ChapterPlane(uv);
                float time = ChapterClock();
                float amount = ChapterAmount(chapter);
                float2 waterEdge = min(uv - _WaterRegion.xy, _WaterRegion.xy + _WaterRegion.zw - uv);
                float mud = smoothstep(0.0, 0.035, min(waterEdge.x, waterEdge.y));
                float effect = amount * mud;
                float2 current = input.current;
                [branch] if (_SwampVertexFlow <= 0.5)
                {
                    current = SwampCurrent(p, time);
                }
                float2 folded = p * float2(12.0, 18.0) + current * (3.0 * _Viscosity);
                float foldA = folded.x + sin(folded.y * 0.6 - time * 0.35) * 2.2;
                float foldB = folded.y * 0.7 + sin(folded.x * 0.55 + time * 0.23) * 1.8;
                float folds = sin(foldA) * 0.65 + sin(foldB) * 0.35;
                float2 slope = float2(cos(foldA), cos(foldB)) * _Viscosity * 0.32;
                float2 refract = slope * _Distortion;
                float3 art;
                // 网页实时回退与色差烘焙只从一个坐标取原画。烘焙还会归零 refract 的位移幅度。
                [branch] if (_FlowDistance == 0.0)
                {
                    art = ChapterArtRect(uv, refract * mud, amount, _ArtUVRect);
                }
                else
                {
                    // 保留原有双相回流。混合权重在回卷与交接中点平滑变化。
                    float phase = frac(time * 0.085);
                    float phaseB = frac(phase + 0.5);
                    float weight = 1.0 - abs(phase * 2.0 - 1.0);
                    weight = weight * weight * (3.0 - 2.0 * weight);
                    float3 artA = ChapterArtRect(uv, (current * ((phase - 0.5) * _FlowDistance) + refract) * mud, amount, _ArtUVRect);
                    float3 artB = ChapterArtRect(uv, (current * ((phaseB - 0.5) * _FlowDistance) + refract) * mud, amount, _ArtUVRect);
                    art = lerp(artB, artA, weight);
                }
                // 厚泥用宽钝反光与深褶皱，区别于清澈湖水的银白高光与蓝色焦散。
                float3 normal = normalize(float3(-slope, 1.0));
                float specular = pow(saturate(dot(normal, normalize(float3(-0.35, 0.5, 1.0)))), 24.0);
                float ridge = pow(saturate(folds * 0.5 + 0.5), 7.0);
                float oily = SwampNoise(p * 4.2 + current * 0.9 - time * float2(0.08, 0.03));
                float3 film = lerp(_Accent.rgb, _Secondary.rgb, oily);
                float3 color = lerp(art, art * float3(0.68, 0.82, 0.47), effect * (0.2 + oily * 0.30) * _MudDepth);
                color *= 1.0 - saturate(-folds * 0.7 + 0.2) * _MudDepth * effect;
                // 用已有的油膜噪声区分亮暗泥脊，湿亮留在泥褶上。
                float wetRidge = ridge * lerp(0.8, 1.18, oily);
                color += film * (specular * 0.27 + wetRidge * 0.20) * _Glow * effect;
                // 九处泡口仍各自鼓起和破裂，少量回流让余波跟着泥面走。
                float2 ventUV = p + current * 0.006;
                float3 bubbles = SwampBubble(ventUV, float2(-0.66, 0.25), time, 0.08)
                    + SwampBubble(ventUV, float2(0.66, 0.24), time, 0.23)
                    + SwampBubble(ventUV, float2(-0.68, -0.25), time, 0.39)
                    + SwampBubble(ventUV, float2(0.64, -0.28), time, 0.52)
                    + SwampBubble(ventUV, float2(-0.34, 0.01), time, 0.17)
                    + SwampBubble(ventUV, float2(0.38, 0.02), time, 0.61)
                    + SwampBubble(ventUV, float2(-0.23, -0.36), time, 0.32)
                    + SwampBubble(ventUV, float2(0.23, 0.35), time, 0.46)
                    + SwampBubble(ventUV, float2(0.10, -0.20), time, 0.04);
                color *= 1.0 - bubbles.y * _MudDepth * _BubbleStrength * effect;
                color += (_Accent.rgb * bubbles.x * 0.50 + _Secondary.rgb * bubbles.z * 0.26) * _BubbleStrength * _Glow * effect;
                // 低雾和三股局部上升的气团共用一次取样，混合保留原画泥纹和棋盘边缘可读性。
                [branch] if (_GasStrength > 0.0)
                {
                    float2 fogUV = p * float2(3.2, 5.8) + current * 0.65 + float2(0.0, -time * 0.22);
                    float fog = SwampNoise(fogUV);
                    float banks = smoothstep(0.38, 0.76, fog);
                    float wisps = SwampWisp(ventUV, float2(-0.68, -0.25), time, 0.39, fog)
                        + SwampWisp(ventUV, float2(0.64, -0.28), time, 0.52, fog)
                        + SwampWisp(ventUV, float2(0.66, 0.24), time, 0.23, fog);
                    float gas = min((banks * 0.18 + wisps * 0.72) * _GasStrength * effect, 0.52);
                    color = lerp(color, _GasColor.rgb * (0.46 + fog * 0.44), gas);
                }
                return ChapterOutput(color, chapter, amount);
            }
            ENDCG
        }
    }
    Fallback Off
}
