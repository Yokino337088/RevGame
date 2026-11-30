// 星落小径的原画由第一章图集提供，SpriteRenderer 与剧情 RawImage 共用一个 Pass。
// 顶点算慢速漂移，片元只采一次原画；空旷中心只叠很轻的环境光，星点留在林缘。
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
        // 场景时钟和固定预览秒数。负数表示向下一层时间来源回退。
        [HideInInspector] _EffectTime ("场景秒数", Float) = -1
        [HideInInspector] _PreviewTime ("预览秒数", Float) = -1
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

            // 同一份顶点输入适配世界 Sprite 与剧情 RawImage。
            struct Attributes
            {
                float4 position : POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            // 原始图集坐标只给纹理采样，局部坐标只给光效，UI 裁切坐标来自输入顶点。
            struct Varyings
            {
                float4 position : SV_POSITION;
                fixed4 color : COLOR;
                float4 artUv : TEXCOORD0;
                float2 localPosition : TEXCOORD1;
                float4 motion : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _ChapterTex;
            fixed4 _Color, _TextureSampleAdd, _GlowColor, _MistColor;
            float4 _ArtUvRect, _ClipRect;
            float _EffectTime, _PreviewTime, _Speed;
            half _Strength;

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
                float driftY, driftX;
                sincos(time * 0.54, driftY, driftX);
                output.motion = float4(driftX * .014, driftY * .021, frac(time * .39), .65 + .35 * driftY);
                return output;
            }

            // 每个网格至多一颗星。用固定坐标取种子，避免新建粒子、纹理和逐像素循环。
            half StarGlint(float2 localUv, float4 motion)
            {
                float2 grid = (localUv + motion.xy) * float2(23, 14);
                float2 cell = floor(grid);
                float seed = frac(dot(cell, float2(.1732, .3127)) * 13.731);
                float shift = frac(seed * 13.17);
                half2 distanceToStar = abs(frac(grid) - float2(.26 + .48 * shift, .25 + .5 * seed));

                // 软十字星用线性衰减构形，减少大面积光斑对棋子轮廓的干扰。
                half2 arms = saturate(1 - max(distanceToStar.x * half2(5, 22), distanceToStar.y * half2(22, 5)));
                half coreGlow = saturate(1 - max(distanceToStar.x, distanceToStar.y) * 6);
                half pulse = saturate(1 - abs(frac(motion.z + seed * 2) * 2 - 1) * 1.7);
                return step(seed, .28) * pulse * pulse * (max(arms.x, arms.y) * .42 + coreGlow * coreGlow * .58);
            }

            // 保留原画细节和蒙版。星光随林缘往中央淡出，大片棋盘区域跳过星点计算。
            fixed4 Frag(Varyings input) : SV_Target
            {
                fixed4 color = (tex2D(_ChapterTex, input.artUv.xy) + _TextureSampleAdd) * input.color;
                float2 localUv = input.artUv.zw;
                half2 edgeDistance = min(localUv, 1 - localUv);
                half edge = 1 - smoothstep(.07h, .24h, min(edgeDistance.x, edgeDistance.y));
                half glint = 0;
                UNITY_BRANCH if (edge > 0 && _Strength > 0)
                {
                    glint = StarGlint(localUv, input.motion) * edge;
                }

                half ambient = (.003h + edge * .027h) * input.motion.w;
                color.rgb = saturate(color.rgb + (_MistColor.rgb * ambient + _GlowColor.rgb * glint * .34h) * _Strength * input.color.rgb);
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
