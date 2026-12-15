Shader "RevGame/UI/SunwindPortal"
{
    Properties
    {
        // 选阵页写入的一圈时间。离屏预览可直接输入四分之一、二分之一、四分之三。
        _Cycle ("三地往复进度", Range(0, 1)) = 0
        // 空 RawImage 仍会查询材质主纹理。仅保留 uGUI 的兼容槽，不绑定图片，绘制程序不采样。
        [PerRendererData] _MainTex ("UI 空槽", 2D) = "white" {}
        // uGUI 沿用画布的模板、裁剪和透明过渡。
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Use Alpha Clip", Float) = 0
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" "CanUseSpriteAtlas"="False" }
        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }
        Cull Off Lighting Off ZWrite Off ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            // 0 和 1 都落在麦田。所有运动以整圈的整数倍为相位，回程只倒换主题。
            float _Cycle;
            // RectMask2D 的局部裁切范围。
            float4 _ClipRect;

            // 全屏 RawImage 只提供网格、颜色和局部坐标。
            struct VertexInput
            {
                // 画布顶点位置。
                float4 position : POSITION;
                // 未裁切的面板 UV。
                float2 uv : TEXCOORD0;
                // 沿用面板乘色与透明度。
                half4 color : COLOR;
            };

            // 时钟和低频摆动仅按顶点计算，避免全屏重复求值。
            struct Varyings
            {
                // 裁剪空间坐标。
                float4 position : SV_POSITION;
                // 左下角为零的全屏坐标。
                float2 uv : TEXCOORD0;
                // uGUI 局部裁切坐标。
                float2 local : TEXCOORD1;
                // 整圈相位、往返路程、屏幕宽高比、每像素高度。
                float4 clock : TEXCOORD2;
                // 流场慢速漂移和两组阵风。
                float4 wind : TEXCOORD3;
                // 画布乘色。
                half4 color : COLOR;
            };

            // 四段路程等时长。连续相位使荒野的两次出现有不同的流向细节。
            Varyings Vert(VertexInput input)
            {
                Varyings output;
                output.position = UnityObjectToClipPos(input.position);
                output.uv = input.uv;
                output.local = input.position.xy;
                output.color = input.color;
                float cycle = frac(_Cycle);
                float phase = cycle * 6.2831853;
                output.clock = float4(phase, 2.0 - abs(cycle * 4.0 - 2.0), _ScreenParams.x / _ScreenParams.y, 1.0 / _ScreenParams.y);
                output.wind = float4(cos(phase), sin(phase), sin(phase * 3.0), cos(phase * 5.0));
                return output;
            }

            // 小网格的稳定散列。只按位置取值，停下时间时纸纹和星屑都不会闪。
            float Hash(float2 cell)
            {
                float3 v = frac(cell.xyx * float3(0.1031, 0.1030, 0.0973));
                v += dot(v, v.yzx + 33.33);
                return frac((v.x + v.y) * v.z);
            }

            // 把有符号距离变成抗锯齿覆盖率。负值在图案内，边宽按实际像素高度给出。
            float Cover(float d, float aa)
            {
                return saturate(0.5 - d / aa);
            }

            // 四个格点的连续插值给云、热气和海沫提供轮廓，不需要噪声纹理。
            float Noise(float2 p)
            {
                float2 i = floor(p);
                float2 t = frac(p);
                t = t * t * (3.0 - 2.0 * t);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), t.x),
                            lerp(Hash(i + float2(0, 1)), Hash(i + 1.0), t.x), t.y);
            }

            // 云底拉长成剪纸切面，气流只缓慢推移云层。地平线和太阳不跟着风移动。
            half3 Sundown(float2 p, float4 wind, float aa, bool desert)
            {
                float h = saturate((p.y - 0.51) * 2.03);
                half3 clear = desert ? half3(0.488, 0.21, 0.385) : half3(0.098, 0.597, 0.739);
                half3 horizon = desert ? half3(1.0, 0.752, 0.355) : half3(1.0, 0.916, 0.643);
                half3 rose = desert ? half3(0.982, 0.381, 0.214) : half3(1.0, 0.756, 0.336);
                half3 sky = lerp(horizon, rose, smoothstep(0.0, 0.52, h));
                sky = lerp(sky, clear, smoothstep(desert ? 0.41 : 0.29, 1.06, h));
                float2 solar = p - float2((desert ? 0.313 : -0.31) * _ScreenParams.x / _ScreenParams.y, 0.742);
                float radius = desert ? 0.139 : 0.099;
                float r = length(solar);
                float glare = exp2(-6.5 * abs(r - radius));
                sky = lerp(sky, half3(1.0, 0.89, 0.523), glare * (desert ? 0.48 : 0.52));
                float halo = abs(r - radius * 1.24);
                sky += half3(0.16, 0.124, 0.082) * Cover(halo - 0.001, aa);
                half3 light = desert ? half3(1.0, 0.927, 0.582) : half3(1.0, 1.0, 0.918);
                // 西落红日从下方被横向霞带切开。
                float stripe = saturate(-solar.y * 4.25 - 0.064);
                float disk = Cover(r - radius, aa);
                if (desert)
                {
                    disk *= lerp(1.0, smoothstep(stripe - 0.085, stripe + 0.085, frac(8.0 + 49.0 * solar.y)), smoothstep(0.0, 0.12, stripe));
                }
                sky = lerp(sky, light, saturate(disk));
                // 横向高空卷云只留一道亮边，远离太阳时把天顶的冷色透出来。
                float2 cloud = p * float2(3.1, 18.0);
                cloud.y += (0.39 * sin(3.15 * p.x + wind.y * 0.23) + 0.27 * p.x) * h;
                cloud.x += wind.x * 0.34;
                float vapor = Noise(cloud) + 0.31 * Noise(cloud * 2.44 - 0.25 * wind.xy);
                float vaporBand = vapor + 0.058 * sin(p.y * 167.0 + 0.3 * wind.z) - 0.12 * h;
                half3 vaporLight = lerp(light, horizon, smoothstep(0.73, 0.94, vaporBand));
                sky = lerp(sky, vaporLight, smoothstep(0.74, 0.80, vaporBand) * (desert ? 0.40 : 0.72));
                float wisps = 1.0 - smoothstep(0.0, 0.064, abs(vaporBand - 0.752));
                sky += half3(0.13, 0.109, 0.06) * wisps + 0.076 * glare;
                float rays = sin(38.0 * solar.x + 30.0 * solar.y + 0.5 * wind.y);
                sky += half3(0.088, 0.077, 0.036) * glare * smoothstep(0.055, 0.19, -solar.y) * rays;
                return sky;
            }

            // 从左向右推进的阵风。远田纹理密、近处纹理疏，波峰同时改变穗尖和受光。
            float Gust(float2 p, float phase)
            {
                return sin(p.x * 8.0 + p.y * 19.0 + 1.21 * sin(6.4 * p.y + p.x * 4.3 - phase * 2.0) - phase * 5.0);
            }

            // 把成片的明暗起伏拆成顺风的细笔触。近景更疏，风从左侧穿过时，根部相对稳定。
            half3 CropRow(half3 paint, float2 p, float phase, float height, float size, half3 amber, half3 gold)
            {
                float wave = Gust(float2(p.x, height), phase);
                float slope = height + 0.031 * sin(4.37 * p.x + height * 21.0) + 0.046 * min(p.x * p.x, 1.37);
                float dy = (p.y - slope) / size;
                float bend = 0.37 + wave * 0.27;
                float brush = p.x / size - (dy + 0.22 * dy * dy) * bend;
                float2 fiber = float2(brush * 23.0, dy * 1.8 + height * 14.31);
                float grain = Noise(fiber);
                float tuft = Noise(float2(brush * 3.9, height * 104.0 + dy));
                float tip = dy + wave * 0.09 + 0.29 * (grain - 0.5) + 0.37 * (tuft - 0.5);
                float mask = 1.0 - smoothstep(-0.19, 0.08, tip);
                float light = saturate(0.89 + dy * 0.89 + tuft * 0.39 - 0.27 * wave);
                half3 tint = lerp(amber, gold, light);
                tint += (0.44 - grain) * 0.23 * smoothstep(-0.95, 0.06, dy);
                tint += half3(0.13, 0.109, 0.072) * smoothstep(-0.24, 0.0, tip);
                return lerp(paint, tint, mask);
            }

            // 先画远山和起伏的麦垄，再绘制近处的风痕和掠过波峰的细光。
            half3 Wheatland(float2 p, float phase, float4 wind, float aa)
            {
                half3 paint = Sundown(p, wind, aa, false);
                float ridge = 0.588 + 0.042 * sin(p.x * 6.3) + 0.06 * Noise(float2(p.x * 7.1, 4.3));
                paint = lerp(paint, half3(0.801, 0.641, 0.324), Cover(p.y - ridge, aa));
                float hills = 0.553 + 0.042 * cos(p.x * 5.0) + 0.028 * Noise(float2(p.x * 16.0, 2.1));
                paint = lerp(paint, half3(0.579, 0.504, 0.172), Cover(p.y - hills, aa));
                // 两种尺度的亮带在田间传递，窄亮边沿着整道麦浪滑过。
                float2 ground = float2(p.x, p.y + 0.051 * sin(p.x * 5.7) + 0.12 * p.y * p.y);
                float gust = Gust(ground, phase);
                float fine = Noise(ground * float2(12, 61) + wind.xy * 0.7);
                float folds = sin(ground.y * 39.0 + 1.65 * gust + 0.8 * fine);
                float depth = saturate(0.41 + 0.39 * gust + 0.27 * folds + 0.39 * fine);
                half3 barley = lerp(half3(0.85, 0.415, 0.056), half3(1.0, 0.834, 0.23), depth);
                barley += half3(0.06, 0.097, 0.26) * smoothstep(0.78, 1.0, folds) * depth;
                // 麦垄中间的碎金顺着风脊掠过，避免随机点跟随时间闪烁。
                float glints = sin(233.0 * ground.y + fine * 10.0 + 1.55 * gust);
                barley += half3(0.11, 0.143, 0.127) * smoothstep(0.46, 0.95, glints) * smoothstep(0.55, 0.87, depth);
                float top = 0.498 + 0.047 * sin(p.x * 4.0 + 1.75) + 0.015 * fine;
                paint = lerp(paint, barley, Cover(p.y - top, aa));
                UNITY_BRANCH
                if (p.y < 0.48)
                {
                    paint = CropRow(paint, p, phase, 0.306, 0.101, half3(0.938, 0.534, 0.059), half3(1.0, 0.901, 0.331));
                    paint = CropRow(paint, p, phase, 0.176, 0.128, half3(0.72, 0.32, 0.041), half3(1.0, 0.755, 0.131));
                    paint = CropRow(paint, p, phase, 0.044, 0.155, half3(0.46, 0.195, 0.021), half3(0.977, 0.603, 0.103));
                }
                // 光道顺着地形弯曲，在低处的背光面上掠过，避免叠一排固定前景。
                float2 sunDir = p - float2(-0.31 * _ScreenParams.x / _ScreenParams.y, 0.62);
                float sun = exp2(-7.0 * dot(sunDir, sunDir));
                float ribbon = sin(54.0 * ground.y + 1.5 * gust + 0.9 * fine);
                float gild = smoothstep(0.88, 1.0, ribbon) * smoothstep(0.28, 0.94, gust);
                paint += half3(0.116, 0.14, 0.079) * gild * (1.0 - smoothstep(0.35, 0.5, p.y));
                paint = lerp(paint, half3(1.0, 0.978, 0.633), 0.29 * sun);
                return paint;
            }

            // 砂岩柱的顶面较平，向下放宽，两层断崖之间露出被风蚀的缓坡。
            float Bluff(float2 p, float peak, float width)
            {
                float depth = peak - p.y;
                float foot = saturate((depth - peak * 0.54) * 11.0);
                float side = abs(p.x) - width - depth * 0.085 - 0.075 * foot;
                return max(side, -depth + 0.12 * abs(p.x));
            }

            // 两翼剪影由远处台地和近处竖向柱体组成，分层线随高度弯曲。
            half3 Badlands(half3 paint, float2 p, float aa)
            {
                float2 rock = p;
                rock.x += 0.002 * sin(104.0 * p.y + p.x * 21.0);
                rock.y += 0.004 * sin(p.x * 51.0) + 0.002 * sin(p.x * 137.0);
                float baseRock = rock.y + 0.47 * rock.x - 0.20;
                float farRock = rock.y + 0.59 * rock.x - 0.287 - 0.011 * sin(rock.x * 39.0);
                half3 slope = lerp(half3(0.56, 0.126, 0.113), half3(0.994, 0.49, 0.169), smoothstep(-0.075, 0.0, farRock));
                paint = lerp(paint, slope, 0.82 * Cover(farRock, aa));
                float d = min(Bluff(rock - float2(0.032, 0.0), 0.297, 0.043),
                    Bluff(rock - float2(0.134, 0.0), 0.226, 0.021));
                d = min(d, baseRock);
                float shelf = frac((rock.y + p.x * 0.24) * 13.0 + 0.08 * sin(63.0 * rock.y));
                float lit = smoothstep(0.16, 0.27, frac(rock.x * 21.0 + 0.06 * shelf + rock.y * 1.41));
                lit *= 0.6 + 0.4 * smoothstep(-0.045, -0.004, d);
                float groove = smoothstep(0.72, 0.89, sin(304.0 * rock.x + rock.y * 26.0 + 0.54 * shelf));
                lit *= 1.0 - 0.21 * groove;
                half3 strata = lerp(half3(0.37, 0.10, 0.15), half3(0.85, 0.269, 0.086), lit);
                strata *= 0.63 + 0.42 * smoothstep(0.13, 0.28, shelf);
                strata += half3(0.16, 0.075, 0.03) * smoothstep(0.84, 0.98, shelf);
                strata = lerp(strata, half3(1.0, 0.62, 0.20), smoothstep(-0.008, -0.003, d));
                paint = lerp(paint, half3(0.33, 0.095, 0.129), Cover(d - 0.0012, aa));
                paint = lerp(paint, strata, Cover(d, aa));
                // 一道近景红沙坡遮住石柱的脚，金色细线勾出脊背。
                float dune = 0.114 - p.x * 0.24 + 0.012 * sin(24.0 * p.x);
                float crest = p.y - dune;
                half3 sand = lerp(half3(0.37, 0.09, 0.135), half3(0.96, 0.417, 0.102), smoothstep(-0.074, 0.0, crest));
                sand = lerp(sand, half3(1.0, 0.81, 0.43), smoothstep(-0.008, -0.002, crest));
                paint = lerp(paint, sand, Cover(crest, aa));
                return paint;
            }

            // 远处受热的空气自下而上扰动景物轮廓，近景岩壁与沙丘仍钉在地面。
            half3 Canyon(float2 p, float2 side, float phase, float4 wind, float aa)
            {
                float envelope = 1.0 - smoothstep(0.06, 0.37, abs(p.y - 0.50));
                float plume = sin(p.y * 57.0 - phase * 9.0 + 2.6 * sin(p.x * 17.0 + p.y * 19.0 - phase * 3.0));
                float2 air = p + float2(plume * 0.0035, 0.0048 * sin(p.x * 35.0 + plume + p.y * 32.0 - phase * 7.0)) * envelope;
                half3 paint = Sundown(air, wind, aa, true);
                // 平顶孤峰在日轮前更亮，底部被沙尘吞没。
                float haze = saturate(0.9 - 4.5 * (p.y - 0.477));
                float ridge = 0.534 + 0.044 * Noise(float2(air.x * 14.0, 0.31));
                float2 plateau = float2(air.x + 0.0026 * sin(air.y * 178.0), air.y - 0.478);
                float buttes = min(Bluff(plateau + float2(0.58, 0.0), 0.245, 0.061),
                    Bluff(plateau + float2(0.417, 0.0), 0.165, 0.014));
                buttes = min(buttes, Bluff(plateau - float2(0.48, 0.0), 0.139, 0.031));
                buttes = min(buttes, Bluff(plateau - float2(0.727, 0.0), 0.239, 0.056));
                float glow = exp2(-4.8 * abs(air.x - 0.556));
                half3 rock = lerp(half3(0.607, 0.169, 0.223), half3(0.977, 0.412, 0.172), glow);
                paint = lerp(paint, lerp(rock, half3(1.0, 0.565, 0.201), haze), Cover(min(air.y - ridge, buttes), aa));
                // 贴地海市蜃楼与多层沙垄沿水平方向流动。
                float heat = saturate(1.0 - 9.3 * abs(air.y - 0.472));
                paint += half3(0.294, 0.29, 0.112) * heat * (0.66 + 0.34 * plume);
                float ripples = 0.5 + 0.5 * cos(p.x * 6.0 + wind.y);
                float slope = p.y + 0.056 * sin(p.x * 4.1 + p.y * 12.0) - 0.11 * p.x * p.x;
                float dune = slope + 0.011 * sin(air.x * 16.0 - phase * 3.0 + 4.0 * p.y);
                half3 sand = lerp(half3(0.726, 0.226, 0.123), half3(1.0, 0.704, 0.267), saturate(0.45 + 0.51 * sin(dune * 29.0 + ripples)));
                sand += half3(0.087, 0.064, 0.01) * smoothstep(0.75, 0.93, sin(dune * 55.0));
                paint = lerp(paint, sand, Cover(dune - 0.431, aa));
                paint = lerp(paint, half3(0.571, 0.123, 0.181), 0.82 * (1.0 - smoothstep(-0.04, 0.216, slope)));
                // 一束淡金光穿过尘埃，热流在遮光边缘留下随时间变化的错位。
                float mantle = sin(29.0 * air.x + 8.0 * air.y + 0.42 * wind.x);
                float sunBeam = glow * (0.76 + 0.24 * mantle) * smoothstep(0.03, 0.47, air.y);
                paint += half3(0.137, 0.109, 0.036) * sunBeam;
                float drift = Noise(float2(12.0 * p.x - wind.z, 57.0 * slope + 0.5 * wind.x));
                paint += (drift - 0.5) * 0.095 * saturate(1.0 - p.y * 1.7);
                float windLine = sin(air.y * 95.0 - air.x * 3.0 + plume * 0.33);
                paint += half3(0.157, 0.117, 0.074) * envelope * smoothstep(0.81, 1.0, windLine) * (0.5 + 0.5 * cos(p.x * 18.0 - phase * 6.0));
                UNITY_BRANCH
                if (side.x < 0.64 && side.y < 0.56)
                {
                    float2 nearRock = side * (p.x < 0.0 ? float2(1.17, 1.20) : float2(0.86, 0.87));
                    paint = Badlands(paint, nearRock, aa);
                }
                return paint;
            }

            // 每格至多一颗明点。风沙与麦田取四角芒，入海后空心化成气泡。
            half3 Dust(half3 paint, float2 p, float phase, float sea, float aa)
            {
                float2 cell = floor(p);
                float seed = Hash(cell);
                float2 center = 0.5 + 0.31 * sin(float2(38.4, 81.3) * seed + phase * float2(1.0, 2.0));
                float2 local = (frac(p) - center) * 0.13;
                float pulse = 0.55 + 0.45 * cos(phase * 4.0 + 217.0 * seed);
                float size = lerp(0.002, 0.013, seed * seed) * (0.6 + pulse * 0.4);
                float r = length(local);
                float star = abs(local.x) + abs(local.y) + 280.0 * abs(local.x * local.y) - size;
                float core = Cover(star, aa);
                float rim = Cover(abs(r - size) - 0.00086, aa);
                float gleam = Cover(length(local - size * float2(-0.33, 0.38)) - 0.21 * size, aa);
                half3 glow = lerp(half3(1.0, 0.971, 0.64), half3(0.91, 1.0, 1.0), sea);
                float bubble = saturate(0.8 * rim + gleam + 0.16 * Cover(r - size, aa));
                float strength = lerp(core, bubble, sea);
                return lerp(paint, glow, saturate(strength * (0.46 + pulse) + 0.16 * saturate(1.0 - r * 41.0) * pulse));
            }

            // 海水折射形成的游丝亮斑，同时用作薄泡沫的空隙。
            float Lace(float2 p, float phase)
            {
                p += 0.57 * sin(p.yx * 1.77 + phase);
                float2 offset = sin(p.yx * 1.12 + 0.84 * sin(p * 0.88 - phase * 2.0));
                float cell = sin(p.x + offset.x) + cos(p.y - offset.y);
                return 1.0 - smoothstep(0.09, 0.52, abs(cell));
            }

            // 从右上方斜拍上岸。主浪退走后，岸边保留湿沙与上一道破碎的泡沫。
            half3 Tideland(float2 p, float phase, float4 wind, float aa)
            {
                float along = p.x - 0.36 * p.y;
                float distance = p.y + 0.31 * p.x - 0.231 + 0.057 * sin(4.6 * along);
                float2 chop = float2(along * 11.0, distance * 26.0);
                float foam = Noise(chop + 0.72 * wind.zw);
                float froth = Noise(chop * 3.4 - wind.xy);
                float shore = distance + 0.046 * sin(11.6 * along - 2.0 * phase) + 0.026 * sin(22.0 * along + 3.0 * phase);
                // 涨水和落水速度不同，波顶先折起，再摊成浅浅的弧形。
                float beat = 6.0 * phase - along * 1.27;
                float front = shore + 0.101 * sin(beat) + 0.018 * sin(2.0 * beat + 0.49);
                float crest = front + 0.041 * (foam - 0.5) + 0.014 * (froth - 0.5);
                float wet = smoothstep(-0.175, -0.073, shore + 0.019 * foam);
                half3 beach = lerp(half3(1.0, 0.807, 0.501), half3(0.63, 0.813, 0.711), wet);
                beach += half3(0.059, 0.063, 0.092) * sin(21.0 * shore);
                float rake = sin(121.0 * shore + foam * 3.14);
                beach += half3(0.062, 0.048, 0.022) * (0.65 * rake + froth - 0.5) * wet;
                // 透底薄水、青绿浅滩、外海蓝依次加深。波纹只扰动水面，岸线不随屏幕倾斜。
                float2 surface = float2(along * 16.0, distance * 37.0);
                float refract = Lace(surface, phase * 2.0);
                float light = 0.12 * sin(11.0 * distance + 2.4 * foam - phase * 2.0);
                float depth = saturate(distance + light + 0.077 * foam);
                half3 water = lerp(half3(0.539, 0.975, 0.835), half3(0.0, 0.741, 0.834), smoothstep(0.06, 0.59, depth));
                water = lerp(water, half3(0.01, 0.237, 0.627), smoothstep(0.42, 1.087, depth));
                water += half3(0.176, 0.142, 0.092) * refract * (0.28 + 0.72 * foam);
                half3 paint = lerp(beach, water, Cover(-crest, aa * 2.0) * (0.46 + 0.54 * smoothstep(0.01, 0.129, front)));
                // 错开第二条浪脊，轻薄的白沫在两轮拍岸之间逐渐散开。
                float swell = frac(1.94 * (distance + 0.021 * foam + 0.032 * sin(8.9 * along + wind.z)) + phase * (6.0 / 6.2831853));
                float ring = 1.0 - smoothstep(0.004, 0.028, abs(swell - 0.52));
                float lip = 1.0 - smoothstep(0.0045, 0.021, abs(crest - 0.008));
                // 浪头下侧的投影沿滩移动，区分浪花、浪下的薄水和湿沙。
                paint *= 1.0 - 0.16 * (1.0 - smoothstep(0.003, 0.039, abs(crest + 0.012)));
                float frothMask = (1.0 - smoothstep(0.027, 0.129, abs(crest - 0.023))) * smoothstep(0.0, 0.015, crest);
                float holes = Lace(chop * 4.21, phase * 2.0);
                float glimmer = smoothstep(0.73, 0.94, foam) * smoothstep(0.74, 0.985, sin(201.0 * p.y - phase * 8.0 + 4.5 * froth));
                float beachLine = 1.0 - smoothstep(0.001, 0.006, abs(crest + 0.008 + froth * 0.009));
                float wash = 0.48 * beachLine + 0.68 * glimmer * smoothstep(0.0, 0.11, front) + lip + frothMask * (0.94 * holes + 0.44 * froth) + ring * smoothstep(0.12, 0.29, front) * (0.39 + 0.51 * foam);
                wash += (1.0 - smoothstep(0.001, 0.008, abs(shore + 0.12 + 0.021 * froth))) * wet * saturate(-front * 9.0);
                return lerp(paint, half3(0.995, 1.0, 0.98), saturate(wash));
            }

            // 保持视口与读字区域不动，只让风、热气或浪头在各自的景深上行走。
            half4 Frag(Varyings input) : SV_Target
            {
                float phase = input.clock.x;
                float aspect = input.clock.z;
                float pixel = input.clock.w;
                float aa = max(0.0009, pixel * 1.35);
                float4 wind = input.wind;
                float2 p = float2((input.uv.x - 0.5) * aspect, input.uv.y);
                float2 q = input.uv - 0.5;
                float2 side = float2(aspect * 0.5 - abs(p.x), p.y) * max(1.0, 1.74 / aspect);
                // 麦浪化沙，海潮从右上漫入，退潮后按原路回到麦田。只在交界同时计算两幅景。
                float ribbon = 0.067 * sin(p.x * 5.1 + phase * 2.0) + 0.026 * sin(p.x * 13.5 + wind.z);
                float road = input.clock.y;
                float field = 1.0 - smoothstep(0.396, 0.604, road - 0.32 * q.x + 0.53 * ribbon);
                float tide = road + 0.364 * (q.y + q.x * 0.61 + ribbon) - 1.5;
                float sea = smoothstep(-0.074, 0.074, tide);
                float desert = saturate(1.0 - field - sea);
                half3 paint = 0;
                UNITY_BRANCH
                if (field > 0.0)
                {
                    paint += Wheatland(p, phase, wind, aa) * field;
                }
                UNITY_BRANCH
                if (desert > 0.0)
                {
                    paint += Canyon(p, side, phase, wind, aa) * desert;
                }
                UNITY_BRANCH
                if (sea > 0.0)
                {
                    paint += Tideland(p, phase, wind, aa) * sea;
                }
                // 用宽缓的漫射光压低卡牌背后的对比，不给正文套生硬的矩形框。
                float2 zone = q * float2(2.18, 1.64);
                float focus = 1.0 - smoothstep(0.1, 0.65, dot(zone, zone));
                half3 haze = float3(1.0, 0.90, 0.59) * field + float3(1.0, 0.714, 0.456) * desert + float3(0.693, 0.972, 0.881) * sea;
                // 换景时用泡沫的窄亮边把海色接到暖沙上，避免大面积混成灰色。
                float breakers = 1.0 - smoothstep(0.002, 0.044, abs(tide + 0.011 * sin(36.0 * p.x + 5.0 * phase)));
                paint = lerp(paint, half3(0.964, 1.0, 0.935), breakers * 0.71);
                paint = lerp(paint, haze, focus * 0.58);
                paint *= 1.0 - dot(q, q) * 0.286;
                paint = lerp(paint, Dust(paint, p * 7.7, phase, sea, aa), (1.0 - focus) * 0.82);
                float grain = Hash(floor(p / pixel));
                paint += (grain - 0.5) * 0.045;
                #ifndef UNITY_COLORSPACE_GAMMA
                paint = GammaToLinearSpace(saturate(paint));
                #endif
                half4 color = half4(paint, 1.0) * input.color;
                #ifdef UNITY_UI_CLIP_RECT
                color.a *= UnityGet2DClipping(input.local, _ClipRect);
                #endif
                #ifdef UNITY_UI_ALPHACLIP
                clip(color.a - 0.001h);
                #endif
                return color;
            }
            ENDCG
        }
    }
    Fallback Off
}
