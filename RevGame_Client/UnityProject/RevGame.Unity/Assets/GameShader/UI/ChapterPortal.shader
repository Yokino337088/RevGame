Shader "RevGame/UI/ChapterPortalBackdrop"
{
    Properties
    {
        // 全屏 Image 仅提供顶点颜色及透明度；两张独立纹理由该材质持有，使用同一套全幅 UV。
        [PerRendererData] _MainTex ("UI Texture", 2D) = "white" {}
        _BackdropTex ("传送门原画（sRGB）", 2D) = "white" {}
        // 线性数据：R 石拱光轨，G 门内雾流，B 暖光，A 从左门脚经拱顶到右门脚的相位。
        _MotionMask ("传送门动效遮罩（线性 RGBA）", 2D) = "black" {}
        // 青金两色分别用于门膜和沿石拱传递的高光。
        _AetherColor ("薄荷魔力", Color) = (0.30, 0.89, 0.67, 1)
        _GoldColor ("蜂蜜金光", Color) = (1, 0.77, 0.32, 1)
        // 强度为零时保留已校正阅读对比度的原画。速度为 Unity 时间的倍率，零表示静帧。
        _EffectStrength ("动效强度", Range(0, 1)) = 0.84
        _FlowSpeed ("流动速度", Range(0, 2)) = 1
        // 只压低标题和页脚后方的亮度，卡面颜色由卡片自身负责。
        _TextShade ("文字背景压暗", Range(0, 0.8)) = 0.45
        // 遵守 uGUI 的遮罩、像素裁剪和 CanvasGroup 透明度。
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
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" "PreviewType" = "Plane" "CanUseSpriteAtlas" = "False" }
        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }
        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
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

            // 经过 sRGB 解码的静态原画。
            sampler2D _BackdropTex;
            // 与原画同构图的线性数据，A 通道保存弧长相位。
            sampler2D _MotionMask;
            // Unity 提供的原画尺寸，zw 分别为像素宽高。
            float4 _BackdropTex_TexelSize;
            // 青色门雾和青色飞光的乘色。
            half4 _AetherColor;
            // 金色飞光、灯笼呼吸和光尘的乘色。
            half4 _GoldColor;
            // 0 到 1 的动效权重。
            half _EffectStrength;
            // 标题和页脚下方的最大压暗量。
            half _TextShade;
            // Unity 时间的倍率。
            float _FlowSpeed;
            // RectMask2D 启用裁剪时传入画布局部矩形。
            float4 _ClipRect;

            // 背景不依赖 Sprite UV。uGUI 顶点色传递透明度和画布乘色。
            struct PortalVertex
            {
                // uGUI 的本地顶点位置。
                float4 position : POSITION;
                // 画布对背景的乘色及透明度。
                half4 color : COLOR;
            };

            // 屏幕坐标用于原画取样和文字保护；局部坐标只用于 RectMask2D。
            struct PortalVaryings
            {
                // 光栅化使用的裁剪空间位置。
                float4 position : SV_POSITION;
                // 除以 w 后得到与视口一致的 0 到 1 坐标。
                float4 screen : TEXCOORD0;
                // RectMask2D 裁剪使用的画布局部位置。
                float2 localPosition : TEXCOORD1;
                // 左、右灯笼的本帧亮度。
                half2 lanternPulse : TEXCOORD2;
                // 从顶点传到片元的画布乘色和透明度。
                half4 color : COLOR;
            };

            // 左右烛光的缓慢变化在顶点求值，避免全屏像素反复计算同一时钟。
            PortalVaryings Vert(PortalVertex vertex)
            {
                PortalVaryings output;
                output.position = UnityObjectToClipPos(vertex.position);
                output.screen = ComputeScreenPos(output.position);
                output.localPosition = vertex.position.xy;
                float time = _Time.y * _FlowSpeed;
                output.lanternPulse = .68h + .32h * sin(time * float2(2.07, 2.61) + float2(.3, 1.2));
                output.color = vertex.color;
                return output;
            }

            // 共用同一张裁切矩形。限制最大裁切量，让超宽和较窄窗口都能保留拱沿与两侧门柱。
            float2 ArtworkUV(float2 screenUV, float viewAspect)
            {
                float aspect = _BackdropTex_TexelSize.z / max(_BackdropTex_TexelSize.w, 1.0);
                float2 crop = clamp(float2(viewAspect / aspect, aspect / viewAspect), .84, 1.0);
                return (screenUV - .5) * crop + .5;
            }

            // 遮罩 A 按实际石拱弧长编码。飞光首尾渐隐，经过门脚的循环接缝时没有硬切。
            half FlowingLight(float phase, float head, float tailLength)
            {
                float distanceBehind = frac(head - phase);
                half pulse = (half)(smoothstep(0.0, .018, distanceBehind)
                    * (1.0 - smoothstep(.028, tailLength, distanceBehind)));
                return pulse * pulse;
            }

            // 单层光尘沿门内上升。格中留边以隐藏换格，点面平方衰减防止出现硬像素边。
            half FloatingPollen(float2 uv, float time)
            {
                float2 grid = uv * float2(49.0, 30.0) - float2(.19, .51) * time;
                float2 cell = floor(grid);
                float3 seed = frac(cell.xyx * float3(.1031, .11369, .13787));
                seed += dot(seed, seed.yzx + 19.19);
                seed = frac((seed.xxy + seed.yzz) * seed.zyx);
                float2 offset = (frac(grid) - (.22 + .56 * seed.xy)) * float2(1.0, .80);
                half dotLight = (half)saturate(1.0 - dot(offset, offset) * lerp(47.0, 125.0, seed.x));
                half twinkle = (half)(1.0 - abs(2.0 * frac(time * .39 + seed.z) - 1.0));
                return dotLight * dotLight * twinkle * (half)step(.866, seed.z);
            }

            // 按 1920×1080 安全设计框定位两处渐隐的暗衬，窗口裁切原画时暗衬仍跟住文字。
            half TextContrast(float2 screenUV, float viewAspect)
            {
                const float designAspect = 16.0 / 9.0;
                float2 design = (screenUV - .5) * max(float2(viewAspect / designAspect, designAspect / viewAspect), 1.0) + .5;
                half title = (half)((1.0 - smoothstep(.05, .23, abs(design.x - .5)))
                    * (1.0 - smoothstep(.035, .12, abs(design.y - .89))));
                half footer = (half)((1.0 - smoothstep(.13, .33, abs(design.x - .5)))
                    * (1.0 - smoothstep(.055, .165, abs(design.y - .125))));
                return 1.0h - _TextShade * max(title, footer);
            }

            // 单个 UI Pass 内采样遮罩和原画各一次。只有门膜覆盖的像素发生轻微折射，石墙与树木保持稳定。
            half4 Frag(PortalVaryings input) : SV_Target
            {
                float2 screenUV = input.screen.xy / input.screen.w;
                float viewAspect = _ScreenParams.x / max(_ScreenParams.y, 1.0);
                float2 uv = ArtworkUV(screenUV, viewAspect);
                half4 mask = tex2D(_MotionMask, uv);
                float time = _Time.y * _FlowSpeed;

                float eddy = sin(uv.x * 33.0 + uv.y * 9.0 - time * .78);
                float stream = sin(uv.y * 57.0 + uv.x * 15.0 + eddy * 2.2 - time * 1.64);
                float2 bend = float2(eddy * .83 + stream * .28, stream * .57)
                    * (.0024 * mask.g * _EffectStrength);
                half3 painting = tex2D(_BackdropTex, uv + bend).rgb;

                // 双向飞光沿同一个烘焙相位运动。门雾、光尘和暖光各自受空间遮罩约束。
                half mintTrail = FlowingLight(mask.a, frac(time * .192 + .31), .22);
                half goldTrail = FlowingLight(1.0 - mask.a, frac(time * .137 + .79), .14);
                half veil = (half)smoothstep(.30, .97, stream) * (.65h + (half)eddy * .35h);
                half warmPulse = lerp(input.lanternPulse.x, input.lanternPulse.y, (half)step(.5, uv.x));
                half pollen = FloatingPollen(uv, time) * mask.g;

                // 高光经原画亮度缓冲后再相加，最后压住文字后的明暗，保留日照和门周的反差。
                half3 emission = _AetherColor.rgb * (mask.r * (.05h + .73h * mintTrail) + mask.g * veil * .16h)
                    + _GoldColor.rgb * (mask.r * .86h * goldTrail + mask.b * warmPulse * .31h + pollen * .56h);
                half3 color = saturate(painting + emission * (1.0h - painting * .56h) * _EffectStrength);
                color *= TextContrast(screenUV, viewAspect) * input.color.rgb;

                half alpha = input.color.a;
                #ifdef UNITY_UI_CLIP_RECT
                alpha *= UnityGet2DClipping(input.localPosition, _ClipRect);
                #endif
                #ifdef UNITY_UI_ALPHACLIP
                clip(alpha - .001h);
                #endif
                return half4(color, alpha);
            }
            ENDCG
        }
    }
}
