// 星落小径由原图集提供。斜光从右上树冠穿出，冷色薄雾与游动星芒主要留在林缘。
// 世界与剧情共用一遍透明绘制，安卓低档在林缘使用离线生成的 RGB 光场。
Shader "RevGame/Background/Chapter01_Tutorial"
{
    Properties
    {
        // RawImage 保留标准 _MainTex 接口。场景与剧情都显式向 _ChapterTex 绑定实际图集。
        [PerRendererData] _MainTex ("UI 原画输入", 2D) = "white" {}
        [NoScaleOffset] _ChapterTex ("章节原画图集", 2D) = "white" {}
        // 顶点色与材质色共同控制场景和剧情里的淡入淡出。
        _Color ("整体颜色", Color) = (1,1,1,1)
        // 0 只显示原画，1 使用完整但克制的光效。
        _Strength ("星光强度", Range(0,1)) = 0.9
        // 倍率控制光带漂移和星点明暗节奏。
        _Speed ("星光速度", Range(0,1)) = 0.5
        // 颜色在片元中与原画叠加；分别留一点冷紫环境光和暖白星芒。
        _GlowColor ("星芒颜色", Color) = (1,0.89,0.97,1)
        _MistColor ("环境光颜色", Color) = (0.54,0.49,0.91,1)
        _BeamColor ("林冠暖光", Color) = (1,0.91,0.72,1)
        _BeamStrength ("林冠斜光强度", Range(0,0.4)) = 0.27
        _HazeStrength ("贴地薄雾强度", Range(0,0.25)) = 0.16
        _MoteStrength ("游动星芒强度", Range(0,0.45)) = 0.39
        // 场景时钟和固定预览秒数。负数表示向下一层时间来源回退。
        [HideInInspector] _EffectTime ("场景秒数", Float) = -1
        [HideInInspector] _PreviewTime ("预览秒数", Float) = -1
        [HideInInspector] _MotionBake ("林间预烘光场", 2D) = "black" {}
        [HideInInspector] _MotionBakeSpeed ("烘焙时的材质速度", Float) = 1
        [PerRendererData] [HideInInspector] _MotionBakeEnabled ("世界背景启用预烘焙", Float) = 0
        // xy 是图集内的起点，zw 是尺寸。用它只为光效还原整张原画的局部坐标。
        _ArtUvRect ("原画图集矩形", Vector) = (0,0,1,1)

        // uGUI 的蒙版、通道写入与 Alpha Clip 契约。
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
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "CanUseSpriteAtlas"="True" "PreviewType"="Plane" }
        Stencil { Ref [_Stencil] Comp [_StencilComp] Pass [_StencilOp] ReadMask [_StencilReadMask] WriteMask [_StencilWriteMask] }
        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            CGPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"
            #include "ChapterMotionAtlas.cginc"

            // 同一份顶点输入适配世界 Sprite 与剧情 RawImage。
            struct Attributes
            {
                float4 position : POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            // 原始图集坐标只采原画，局部坐标用于实时氛围和预烘光场。
            struct Varyings
            {
                float4 position : SV_POSITION;
                fixed4 color : COLOR;
                float4 artUv : TEXCOORD0;
                float2 localPosition : TEXCOORD1;
                // 实时星芒的漂移、周期与呼吸强度。
                float4 motion : TEXCOORD2;
                // x 是实时林雾的偏移，y 是预烘光场的帧游标。
                float2 atmos : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _ChapterTex;
            fixed4 _Color, _TextureSampleAdd, _GlowColor, _MistColor, _BeamColor;
            float4 _ArtUvRect, _ClipRect;
            float _EffectTime, _PreviewTime, _Speed;
            half _Strength;
            // 三个效果各有独立材质幅度，光场按原幅度生成。
            half _BeamStrength, _HazeStrength, _MoteStrength;

            // 整幅原画只需在顶点算出共同的漂移方向和时间相位，片元做线性插值。
            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.position = UnityObjectToClipPos(input.position);
                output.localPosition = input.position.xy;
                output.color = input.color * _Color;
                output.artUv = float4(input.uv, (input.uv - _ArtUvRect.xy) / max(_ArtUvRect.zw, 0.0001));

                // 场景可以冻结指定帧验收；剧情没有场景时钟时继续使用 Unity 时间。
                float time = (_PreviewTime >= 0 ? _PreviewTime : (_EffectTime >= 0 ? _EffectTime : _Time.y)) * _Speed;
                output.motion = 0;
                output.atmos = 0;
                if (_MotionBakeEnabled > 0.5 && _MotionBakeEnabled < 1.5)
                {
                    output.atmos.y = ChapterMotionCursor(time);
                }
                else
                {
                    float driftY, driftX;
                    sincos(time * 0.54, driftY, driftX);
                    output.motion = float4(driftX * .023, driftY * .026, frac(time * .39), .76 + .24 * driftY);
                    output.atmos.x = driftX * .055;
                }
                return output;
            }

            // 每个网格至多一颗星。用固定坐标取种子，避免新建粒子、纹理和逐像素循环。
            half StarGlint(float2 localUv, float4 motion)
            {
                float2 grid = (localUv + motion.xy) * float2(23, 12);
                float2 cell = floor(grid);
                float seed = frac(dot(cell, float2(.1732, .3127)) * 13.731);
                float shift = frac(seed * 13.17);
                half2 distanceToStar = abs(frac(grid) - float2(.26 + .48 * shift, .25 + .5 * seed));

                // 软十字星用线性衰减构形，减少大面积光斑对棋子轮廓的干扰。
                half2 arms = saturate(1 - max(distanceToStar.x * half2(5, 22), distanceToStar.y * half2(22, 5)));
                half coreGlow = saturate(1 - max(distanceToStar.x, distanceToStar.y) * 5);
                half halo = saturate(1 - max(distanceToStar.x, distanceToStar.y) * 2.9);
                half pulse = saturate(1 - abs(frac(motion.z + seed * 2) * 2 - 1) * 1.5);
                return step(seed, .28) * pulse * pulse * (max(arms.x, arms.y) * .32 + coreGlow * coreGlow * .5 + halo * halo * .18);
            }

            // 用两束有方向的柔光和两道不同高度的雾勾勒林缘。天顶衰减让小径底色透出来。
            half3 ForestLight(float2 uv, float4 motion, float mistShift)
            {
                half down = 1.0 - uv.y;
                // 冠光斜落在棋盘外侧的路肩，宽光束托底，细光束沿花丛向下淡出。
                half sky = smoothstep(.17h, .89h, uv.y);
                half beamA = 1.0 - smoothstep(.027h, .16h, abs(uv.x - (.99h - down * .34h)));
                half beamB = 1.0 - smoothstep(.013h, .105h, abs(uv.x - (1.08h - down * .55h)));
                half rays = sky * (beamA * .83h + beamB * .30h) * motion.w;
                half mistA = 1.0 - smoothstep(.025h, .19h, abs(uv.y - (.19h + uv.x * .24h + mistShift)));
                half mistB = 1.0 - smoothstep(.018h, .145h, abs(uv.y - (.76h - uv.x * .43h - mistShift * .6h)));
                half haze = (mistA * .52h + mistB * .38h + .10h) * motion.w;
                return _BeamColor.rgb * (rays * _BeamStrength) + _MistColor.rgb * (haze * _HazeStrength)
                    + _GlowColor.rgb * (StarGlint(uv, motion) * _MoteStrength);
            }

            // 原画始终使用图集 UV。预烘光场使用 0～1 局部 UV，中心无氛围时直接跳过光场和星芒。
            fixed4 Frag(Varyings input) : SV_Target
            {
                float2 localUv = input.artUv.zw;
                UNITY_BRANCH if (_MotionBakeEnabled > 1.5)
                {
                    return fixed4(ForestLight(localUv, input.motion, input.atmos.x), 1.0);
                }
                fixed4 color = (tex2D(_ChapterTex, input.artUv.xy) + _TextureSampleAdd) * input.color;
                half2 edgeDistance = min(localUv, 1 - localUv);
                half canopy = (1.0 - smoothstep(.07h, .25h, min(edgeDistance.x, edgeDistance.y))) * _Strength;
                UNITY_BRANCH if (canopy > 0)
                {
                    half3 light;
                    UNITY_BRANCH if (_MotionBakeEnabled > 0.5)
                    {
                        light = SampleChapterMotion(localUv, input.atmos.y).rgb;
                    }
                    else
                    {
                        light = ForestLight(localUv, input.motion, input.atmos.x);
                    }
                    // 暗一点的林缘托出暖光，中央棋盘底色保持原画。
                    color.rgb = saturate(color.rgb * (1.0 - canopy * half3(.21h, .18h, .06h)) + light * (canopy * input.color.rgb));
                }
                #ifdef UNITY_UI_CLIP_RECT
                color.a *= UnityGet2DClipping(input.localPosition, _ClipRect);
                #endif
                #ifdef UNITY_UI_ALPHACLIP
                clip(color.a - .001);
                #endif
                return color;
            }
            ENDCG
        }
    }
    Fallback "UI/Default"
}
