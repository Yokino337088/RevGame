Shader "RevGame/UI/Yaya Duel Feather"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        // 原稿独立装箱的透明纹理，随擂台材质加载。普通腿法继续使用角色 Sprite 图集。
        _NightRaven ("Night Raven Layers", 2D) = "black" {}
        _Color ("Tint", Color) = (1,1,1,1)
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
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "CanUseSpriteAtlas"="True" }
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
        Blend One OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            Name "Feather"
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"
            #include "DuelStrikeReveal.cginc"

            sampler2D _MainTex;
            sampler2D _NightRaven;
            fixed4 _Color;
            fixed4 _TextureSampleAdd;
            float4 _ClipRect;

            // UV 直接来自 UGUI 的打包 Sprite。坐标用于裁剪，不重新映射图集区域。
            struct Attributes
            {
                float4 position : POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
                float4 reveal : TEXCOORD1;
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
                float2 local : TEXCOORD1;
                float4 reveal : TEXCOORD2;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.position = UnityObjectToClipPos(input.position);
                output.local = input.position.xy;
                output.uv = input.uv;
                output.reveal = input.reveal;
                output.color = input.color * _Color;
                return output;
            }

            // 前后景共享一份装箱图。UV0 已是实际裁切位置，UV1 的局部坐标只在鸦印倒计时中使用。
            half4 RavenMagic(Varyings input)
            {
                half4 art = tex2D(_NightRaven, input.uv);
                if (input.reveal.w > 2.5)
                {
                    float2 delta = input.reveal.xy - .5;
                    float arc = frac(atan2(delta.x, delta.y + .00001) * .159155 + 1);
                    half rim = 1 - smoothstep(.006, .018, abs(length(delta) - .465));
                    half progress = rim * step(arc, input.reveal.z);
                    art.rgb = lerp(art.rgb, half3(.62, 1, .87), progress);
                    art.a = max(art.a, progress);
                }
                art *= input.color;
                art.rgb *= art.a;
                return art;
            }

            // 两种来源共用预乘透明混合，普通腿法额外按局部进度扫亮金色锋面。
            half4 Frag(Varyings input) : SV_Target
            {
                // 技能层取材质绑定图，腿法取 UGUI 传入的 Sprite 纹理。
                UNITY_BRANCH
                if (input.reveal.w > 1.5)
                {
                    half4 magic = RavenMagic(input);
                    #ifdef UNITY_UI_CLIP_RECT
                    magic *= UnityGet2DClipping(input.local, _ClipRect);
                    #endif
                    return magic;
                }
                half4 color = (tex2D(_MainTex, input.uv) + _TextureSampleAdd) * input.color;
                // 负值表示已绘好的命中原画，完整保留透明度和主白芯，不重复加光。
                half2 sweepMask = input.reveal.w < -.5 ? half2(1, 0) : DuelStrikeReveal(input.reveal);
                color.a *= sweepMask.x;
                #ifdef UNITY_UI_CLIP_RECT
                color.a *= UnityGet2DClipping(input.local, _ClipRect);
                #endif
                #ifdef UNITY_UI_ALPHACLIP
                clip(color.a - 0.001h);
                #endif
                if (input.reveal.w < -.5)
                {
                    color.rgb *= color.a;
                    return color;
                }
                half glow = saturate((color.g - color.b) * 2.5h) * smoothstep(0.16h, 0.7h, color.g);
                half pulse = .28h + .74h * DuelStrikeCurrent(input.reveal, _Time.y);
                color.rgb = (color.rgb + half3(0.86h, 0.44h, 0.10h) * glow * pulse
                    + half3(1.0h, .84h, .49h) * sweepMask.y * .79h) * color.a;
                return color;
            }
            ENDCG
        }
    }
}
