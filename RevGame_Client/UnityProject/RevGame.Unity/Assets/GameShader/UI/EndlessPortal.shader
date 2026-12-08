Shader "RevGame/UI/SunwindPortal"
{
    Properties
    {
        // 由 RawImage 绑定底图，其可见裁切 UV 同时用于两张图。
        [PerRendererData] _MainTex ("晴风拱门原画（sRGB）", 2D) = "white" {}
        // R 拱沿，G 云与谷雾，B 暖阳和金色饰纹。
        _MotionMask ("晴风动效遮罩（线性 RGB）", 2D) = "black" {}
        _Mint ("青金风光", Color) = (0.50, 1, 0.81, 1)
        _Gold ("暖金日光", Color) = (1, 0.79, 0.37, 1)
        _Strength ("动效强度", Range(0, 1)) = 0.83
        _FlowSpeed ("流动速度", Range(0, 2)) = 1
        // 保留 uGUI 的模板、裁剪和 CanvasGroup 透明度。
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

            // RawImage 原画做 sRGB 解码，RGB 遮罩按线性范围读取。
            sampler2D _MainTex, _MotionMask;
            // 青金飞光与暖色反光各自的调色。
            half4 _Mint, _Gold;
            // 整体动效权重，调为零时显示同一张底图。
            half _Strength;
            // 拱沿高光、云纹及阳光呼吸的速度倍率。
            float _FlowSpeed;
            // RectMask2D 提供的裁剪范围。
            float4 _ClipRect;

            // 从 RawImage 直接读取裁切后的 UV 和 uGUI 顶点乘色。
            struct VertexInput
            {
                // 本地画布坐标。
                float4 position : POSITION;
                // 原画与遮罩共用的局部 UV。
                float2 uv : TEXCOORD0;
                // CanvasGroup 最终乘色和透明度。
                half4 color : COLOR;
            };

            // 阳光呼吸只取每顶点值，并随同画布数据传到片元。
            struct Varyings
            {
                // 裁剪空间位置。
                float4 position : SV_POSITION;
                // 裁切后的共同 UV。
                float2 uv : TEXCOORD0;
                // 供局部裁剪的坐标。
                float2 local : TEXCOORD1;
                // 时间常量和采样阶段。
                float2 motion : TEXCOORD2;
                // 画布颜色。
                half4 color : COLOR;
            };

            // 顶点侧计算本帧时钟和日光强度，减少大背景每个像素的独立运算。
            Varyings Vert(VertexInput input)
            {
                Varyings output;
                output.position = UnityObjectToClipPos(input.position);
                output.uv = input.uv;
                output.local = input.position.xy;
                output.color = input.color;
                float time = _Time.y * _FlowSpeed;
                output.motion = float2(time, 0.63 + 0.37 * sin(time * 0.79));
                return output;
            }

            // 通过拱门相位推进短光带，摆动只作用于贴图标出的流动区。
            half Sweep(float phase, float head, float tail)
            {
                float distance = frac(head - phase);
                half light = (half)(smoothstep(0.0, 0.025, distance) * (1.0 - smoothstep(0.05, tail, distance)));
                return light * light;
            }

            // 单 Pass 各读一次原画和遮罩。只叠加光强，完整拱门结构保持稳定。
            half4 Frag(Varyings input) : SV_Target
            {
                half4 original = tex2D(_MainTex, input.uv);
                half3 mask = tex2D(_MotionMask, input.uv).rgb;
                float time = input.motion.x;
                float phase = input.uv.x * 0.77 + (input.uv.x - 0.5) * input.uv.y * 0.36 + 0.12;
                half mint = Sweep(phase, time * 0.23 + 0.34, 0.24);
                half gold = Sweep(1.0 - phase, time * 0.16 + 0.15, 0.16);
                half cloud = (half)smoothstep(0.05, 0.98,
                    sin(input.uv.y * 28.0 + input.uv.x * 12.0 - time * 0.84) * 0.49 + 0.5);

                half3 glow = _Mint.rgb * (mask.r * (0.07h + mint * 0.74h) + mask.g * cloud * 0.24h)
                    + _Gold.rgb * (mask.r * gold * 0.64h + mask.b * (half)input.motion.y * 0.48h);
                half4 color = half4(saturate(original.rgb + (1.0h - original.rgb) * glow * _Strength), original.a) * input.color;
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
