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
                float aa = clamp(fwidth(d) * .75, .002, .09);
                return 1 - smoothstep(-aa, aa, d);
            }

            // 局部羽片的中脊向上弯曲，朝末端收尖。两侧的缺口沿斜羽纹生长。
            float Plume(float2 q)
            {
                float u = q.x;
                float arch = 4 * u * (1 - u);
                float v = q.y - arch * (.4 * u - .16);
                float barb = frac(7 * u - abs(v) * 1.12);
                float notch = smoothstep(.65, 1, barb) * .14 * u;
                return abs(v) - arch * (.77 - .34 * u - notch);
            }

            // 振翅的轮廓由翅肩、错开的飞羽、弯喙和三叉尾合成。左右镜像沿用相同的局部方向。
            float Raven(float2 p, float phase)
            {
                float body = length(float2((p.x - .03) * .42, p.y - .12 * p.x)) - .144;
                float head = length(p - float2(.36, .115)) - .122;
                float bill = max(abs(p.y - .103 + .24 * (p.x - .44)) - (.68 - p.x) * .28, .37 - p.x);
                float tailY = abs(p.y + .04 - .1 * p.x);
                float tail = max(max(p.x + .15, -.86 - p.x + .14 * abs(sin(21 * tailY))), tailY + .24 * p.x);
                float d = min(min(body, head), min(bill, tail));
                float beat = .5 + .5 * cos(phase * 8.0);
                float h = p.y - .12 * p.x;
                float u = abs(h) / (h > 0 ? .58 + .37 * beat : .41 + .32 * (1 - beat));
                float front = .19 + u * (.76 - 1.33 * u) + min(h, 0) * .26;
                float tips = .5 + .5 * cos(u * 40 + p.x * 6);
                float cuts = smoothstep(.54, 1, tips) * .145 * smoothstep(.14, .65, u);
                float back = front - (.36 + .33 * u) * (1 - pow(saturate(u), 4)) + cuts;
                float wing = max(max(p.x - front, back - p.x), u - 1);
                return min(d, wing);
            }

            // 玉绿外晕、明绿主体和薄荷白高光按距离叠加，透明区使用预乘输出。
            half4 RavenMagic(float4 data, half4 tint)
            {
                float2 p = data.xy * 2 - 1;
                float t = data.z;
                float kind = data.w;
                float3 jade = float3(.003, .9, .22);
                float3 mint = float3(.71, 1, .78);
                float3 ink = float3(.001, .016, .017);
                float3 lime = float3(.26, 1, .035);
                float3 light = lerp(lime, jade, saturate(tint.b * 1.5 - .38));
                // 沿两个轴平滑衰减，避免光晕在矩形边缘截断。
                float2 window = 1 - smoothstep(.66, 1, abs(p));
                float fade = window.x * window.y * tint.a;
                float d;
                float vein = 0;
                float energy = 0;
                float edgeWidth = .022;
                UNITY_BRANCH
                if (kind < 2.5)
                {
                    float u = data.x;
                    float y = p.y - 4 * u * (1 - u) * (.4 * u - .16);
                    d = Plume(float2(u, p.y));
                    float barbs = pow(saturate(.5 + .5 * sin(68 * u - abs(y) * 11)), 6);
                    vein = .58 * Ink(abs(y) - .022) * Ink(d);
                    energy = Ink(d) * (.018 + .115 * barbs + .36 * pow(saturate(u), 4));
                    energy += .23 * exp2(-8 * abs(u - frac(t * 1.2))) * Ink(d);
                    edgeWidth = .018;
                }
                else if (kind < 3.5)
                {
                    d = Raven(p * 1.12, t);
                    edgeWidth = .012;
                    vein = Ink(length(p - float2(.34, .116)) - .037);
                    float strands = pow(saturate(.5 + .5 * cos(46 * abs(p.y) + 7 * p.x)), 7);
                    energy = Ink(d) * (.025 + .18 * strands * smoothstep(.1, .66, abs(p.y)));
                    light = lerp(jade, lime, smoothstep(-.1, .72, p.x) * .65);
                }
                else if (kind < 4.5)
                {
                    // 一条锋面带两道高速流纹，根部散开，前端合拢。负空间保留墨绿的内刃。
                    float u = data.x;
                    float shape = saturate(1 - p.x * p.x);
                    float h = p.y + .44 * p.x * p.x - .18 + .12 * sin(5 * u + 3 * t);
                    float thick = .33 * shape * (.52 + u);
                    float crest = h - thick;
                    float ripple = sin(17 * u - t * 12 + 4 * h) * .06 * shape;
                    d = abs(h) - thick;
                    float slash = Ink(abs(crest + .068 * shape) - .035 * shape);
                    float threads = Ink(abs(h + ripple + .10 * shape) - .018);
                    vein = (slash + .68 * threads) * saturate(shape * 6);
                    energy = (.42 * exp2(-11 * abs(crest)) + .35 * exp2(-40 * abs(h - ripple))) * shape;
                    energy += .26 * exp2(-9 * abs(crest + .12 + .08 * sin(13 * u - 7 * t))) * Ink(d);
                    edgeWidth = .021;
                    fade = tint.a * smoothstep(0, .082, 1 - abs(p.x)) * window.y;
                }
                else if (kind < 5.5)
                {
                    // 目标头顶的鸦眼，刻度外圈显示剩余时间，内层竖瞳始终朝上。
                    float r = length(p);
                    fade = tint.a * (1 - smoothstep(.92, 1, r));
                    float theta = atan2(p.x, p.y + .00001);
                    float eye = abs(p.y) - .30 * (1 - p.x * p.x * 2.6);
                    float diamond = abs(p.x) + abs(p.y);
                    d = min(r - .63, diamond - .8);
                    vein = max(Ink(abs(eye) - .026), Ink(abs(p.x) * 2.3 + abs(p.y) - .23));
                    float dial = Ink(abs(r - .825) - .042) * step(theta * .159155 + .5, t);
                    energy = dial + .9 * Ink(abs(diamond - .75) - .025);
                    energy += Ink(eye) * (.9 - .55 * smoothstep(0, .25, r));
                    energy += .7 * Ink(abs(r - .69) - .038) * step(.4, cos(theta * 12));
                }
                else if (kind < 6.5)
                {
                    float r = length(p);
                    fade = tint.a * (1 - smoothstep(.92, 1, r));
                    float theta = atan2(p.y, p.x + .00001);
                    float petals = pow(abs(cos(theta * 5 + t * 3)), 8);
                    float echo = cos(theta * 23 - t * 7);
                    float arc = .65 + petals * .125 * (1 - t) + .026 * echo;
                    d = abs(r - arc) - .022 - .038 * (1 - t);
                    vein = Ink(abs(r - arc + .044) - .018);
                    energy = exp2(-14 * abs(r - arc)) + .85 * exp2(-8 * r) + .56 * Ink(abs(r - .51) - .018);
                }
                else if (kind < 7.5)
                {
                    // 星芒由窄亮芯和宽外晕组成，避开整张图变白的过曝。
                    float2 a = abs(p);
                    float spike = min(a.x, a.y) * (1 + 12 * max(a.x, a.y));
                    float core = exp2(-9 * spike - 3 * length(p));
                    float aura = exp2(-10 * length(p));
                    fade = tint.a * (1 - smoothstep(.4, 1, length(p)));
                    return half4(mint * core * 1.65 + jade * (aura * 1.65 + core), saturate(core + aura)) * fade;
                }
                else if (kind < 8.5)
                {
                    // 追踪尾迹在根部和末端同时收细，由两道错相流线组成。
                    float u = data.x;
                    float arc = 4 * u * (1 - u);
                    float v = p.y - arc * (.28 + .19 * sin(8 * u - 12 * t));
                    float glow = exp2(-7 * abs(v)) * arc * .72;
                    float lineA = exp2(-27 * abs(v)) * arc;
                    float lineB = exp2(-33 * abs(v + arc * (.22 + .16 * sin(11 * u + 7 * t)))) * arc;
                    return half4(light * (glow + lineB) + mint * lineA, glow * .56 + lineA * .36) * fade;
                }
                else
                {
                    // 召唤阵。内外环反向转动，六瓣尖叶与断续符文随施法进度展开。
                    float r = length(p);
                    fade = tint.a * (1 - smoothstep(.92, 1, r));
                    float angle = atan2(p.y, p.x + .00001);
                    float leaf = abs(cos(angle * 3 + 2 * t));
                    float wheel = abs(cos(angle * 6 - 3 * t));
                    float ticks = cos(angle * 48 - t * 10);
                    float sigil = abs(r - (.42 + .43 * leaf)) - .009;
                    float border = min(abs(r - .88) - .009, abs(r - .72) - .008);
                    d = min(sigil, border);
                    vein = Ink(abs(r - .804) - .036) * step(.3, ticks);
                    vein += Ink(abs(r - .56) - .016) * smoothstep(.35, .44, wheel);
                    energy = .095 * Ink(r - .9) * r * r + .24 * exp2(-18 * abs(r - .74));
                    energy += Ink(abs(r - .91) - .044) * pow(wheel, 32);
                    edgeWidth = .009;
                }
                float rim = Ink(abs(d) - edgeWidth);
                float halo = exp2(-abs(d) * 25);
                float fill = Ink(d);
                float3 rgb = ink * fill + light * (rim * .85 + halo * .42 + energy) + mint * vein;
                return half4(rgb, saturate(fill + rim + vein + .33 * energy)) * fade;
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
