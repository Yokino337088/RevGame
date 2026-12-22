Shader "RevGame/UI/Yaya Duel Feather"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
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

            // 有符号距离的柔边覆盖率。过渡带由导数适配镜头和分辨率。
            float Ink(float d)
            {
                float aa = max(.003, fwidth(d));
                return 1 - smoothstep(-aa, aa, d);
            }

            // 以羽轴为中心弯曲的梭形距离，尖端收细，侧缘切出羽片缺口。
            float Plume(float2 q)
            {
                float u = saturate(q.x);
                float arch = 4 * u * (1 - u);
                float barb = frac(13 * u - abs(q.y) * 1.4);
                float notch = smoothstep(.77, 1, barb) * .14 * u;
                return max(abs(q.y - arch * .13) - arch * (.67 - .28 * u - notch), abs(q.x - .5) - .5);
            }

            // 朝右的飞鸦。身体、尖喙、尾羽和扇形初级飞羽共享局部坐标，俯冲中连续振翅。
            float Raven(float2 p, float phase)
            {
                // 侧飞时两翼错开，主翼向上扬起，副翼随下拍缩短。
                float body = length(float2((p.x - .03) * .46, p.y - .1 * p.x)) - .132;
                float head = length(p - float2(.35, .11)) - .115;
                float bill = max(abs(p.y - .09 + .15 * (p.x - .45)) - (.68 - p.x) * .30, .38 - p.x);
                float tail = max(abs(p.x + .48) - .27, abs(p.y + .16 + .24 * p.x) - .045 + p.x * .14);
                float d = min(min(body, head), min(bill, tail));
                float beat = .5 + .5 * cos(phase * 12.56637);
                float h = p.y - .11 * p.x;
                float u = abs(h) / (h > 0 ? .63 + .32 * beat : .36 + .32 * (1 - beat));
                float leading = .18 + u * (.6 - 1.23 * u) + min(h, 0) * .35;
                float feathers = frac(u * 6.5 + p.x * .75);
                float cuts = smoothstep(.55, 1, feathers) * .17 * smoothstep(.15, .6, u);
                float trailing = leading - (.35 + .24 * u) * (1 - pow(saturate(u), 4)) + cuts;
                float wing = max(max(p.x - leading, trailing - p.x), u - 1);
                return min(d, wing);
            }

            // UV1.w 区分羽毛、飞鸦、横斩、鸦印、冲击环和星芒。返回预乘色，边缘辉光单独叠加。
            half4 RavenMagic(float4 data, half4 tint)
            {
                float2 p = data.xy * 2 - 1;
                float t = data.z;
                float kind = data.w;
                float3 gold = float3(1, .71, .23);
                float3 jade = float3(.13, 1, .81);
                float3 ink = float3(.025, .013, .073);
                float3 light = lerp(gold, jade, step(.85, tint.g));
                float d;
                float vein = 0;
                float edgeWidth = .026;
                if (kind < 2.5)
                {
                    d = Plume(float2(data.x, p.y));
                    vein = Ink(abs(p.y - .52 * data.x * (1 - data.x)) - .036) * Ink(d);
                }
                else if (kind < 3.5)
                {
                    d = Raven(p, t);
                    edgeWidth = .016;
                    vein = Ink(length(p - float2(.38, .124)) - .03);
                    light = lerp(jade, gold, smoothstep(-.5, .45, p.x));
                }
                else if (kind < 4.5)
                {
                    // 弧刃前缘亮白、后缘墨黑；两侧消隐避免出现矩形裁边。
                    float h = p.y + .62 * p.x * p.x - .24;
                    float thick = .18 * (1 - p.x * p.x) * (1.2 + p.x);
                    d = abs(h) - thick;
                    vein = Ink(abs(h - .48 * thick) - .027) * saturate(thick * 14);
                    light = lerp(gold, light, data.x);
                    edgeWidth = .05;
                }
                else if (kind < 5.5)
                {
                    // 虹膜与菱形瞳孔居中，刻度沿外环递减，镜像双方都能读到剩余时间。
                    float r = length(p);
                    float theta = atan2(p.x, p.y + .00001) * .159155 + .5;
                    float eye = abs(p.y) - .32 * (1 - p.x * p.x * 2.7);
                    d = min(eye, min(abs(r - .69) - .035, abs(p.x) + abs(p.y) - .79));
                    vein = max(Ink(abs(eye) - .036), Ink(abs(p.x) * 2 + abs(p.y) - .21));
                    vein = max(vein, Ink(abs(r - .84) - .044) * step(theta, t));
                    light = gold;
                }
                else if (kind < 6.5)
                {
                    float r = length(p);
                    float theta = atan2(p.y, p.x + .00001);
                    float rays = pow(abs(cos(theta * 8 + t * 6)), 12);
                    d = abs(r - .69) - (.042 + .12 * rays) * (1 - t);
                    vein = Ink(abs(r - .53) - .012) * smoothstep(.12, .8, rays);
                }
                else
                {
                    float2 a = abs(p);
                    float spike = min(a.x, a.y) * (1 + 22 * max(a.x, a.y));
                    float core = exp2(-7 * spike - 3 * length(p)) * saturate(2 - 2 * length(p));
                    return half4((gold + jade * core) * core * 2.7, core) * tint.a;
                }
                float rim = Ink(abs(d) - edgeWidth);
                float halo = exp2(-abs(d) * 22);
                float fade = saturate((1 - max(abs(p.x), abs(p.y))) * 13) * tint.a;
                float fill = Ink(d);
                float3 violet = float3(.29, .09, .55);
                float3 rgb = ink * fill + violet * fill * halo + light * (rim + halo * .42) + float3(1, .94, .67) * vein;
                return half4(rgb, saturate(fill + rim + vein)) * fade;
            }

            // 单次采样。只提亮玉色和金色像素，保留黑鸦轮廓、透明边缘和 UGUI 淡出。
            half4 Frag(Varyings input) : SV_Target
            {
                // 技能图元直接计算覆盖率，旧的普攻图片才需要访问图集。
                UNITY_BRANCH
                if (input.reveal.w > 1.5)
                {
                    half4 magic = RavenMagic(input.reveal, input.color);
                    #ifdef UNITY_UI_CLIP_RECT
                    magic *= UnityGet2DClipping(input.local, _ClipRect);
                    #endif
                    return magic;
                }
                half4 color = (tex2D(_MainTex, input.uv) + _TextureSampleAdd) * input.color;
                half2 sweepMask = DuelStrikeReveal(input.reveal);
                color.a *= sweepMask.x;
                #ifdef UNITY_UI_CLIP_RECT
                color.a *= UnityGet2DClipping(input.local, _ClipRect);
                #endif
                #ifdef UNITY_UI_ALPHACLIP
                clip(color.a - 0.001h);
                #endif
                half glow = saturate((color.g - color.b) * 2.5h) * smoothstep(0.16h, 0.7h, color.g);
                half pulse = .28h + .74h * DuelStrikeCurrent(input.reveal, _Time.y);
                color.rgb = (color.rgb + half3(0.43h, 0.90h, 0.23h) * glow * pulse
                    + half3(.68h, 1.0h, .36h) * sweepMask.y * .79h) * color.a;
                return color;
            }
            ENDCG
        }
    }
}
