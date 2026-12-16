Shader "RevGame/Endless/SunwindBackdrop"
{
    Properties
    {
        _ChapterTex ("无尽战场原画（sRGB）", 2D) = "white" {}
        [Enum(Wheat,0,Mesa,1,Shoal,2)] _Landscape ("地貌", Float) = 0
        // 线性 RGB 分别控制主位移、局部受光和近景细节。
        _MotionMask ("场地动效遮罩（线性 RGB）", 2D) = "black" {}
        _MotionBake ("24 帧线性光场", 2D) = "black" {}
        _Accent ("暖阳", Color) = (1, 0.77, 0.44, 1)
        _Secondary ("晴风", Color) = (0.68, 0.96, 1, 1)
        _Tint ("原画乘色", Color) = (1, 1, 1, 1)
        _Strength ("总动效强度", Range(0, 1)) = 0.93
        _Speed ("时间倍率", Range(0.01, 2)) = 1
        _BoardProtection ("棋盘内的动效衰减", Range(0, 1)) = 0.95
        [HideInInspector] _BoardRect ("棋盘屏幕矩形 xywh", Vector) = (0.30, 0.147, 0.40, 0.706)
        [HideInInspector] _EffectTime ("棋局时钟（秒）", Float) = -1
        [HideInInspector] _PreviewTime ("检查用预览秒数", Float) = -1
        [HideInInspector] _MotionBakeEnabled ("0 静态，1 播放三地序列帧", Float) = 0
        [HideInInspector] _MotionBakeSpeed ("制作时光场倍率", Float) = 1
    }

    SubShader
    {
        Tags { "Queue"="Geometry+1" "RenderType"="Opaque" "CanUseSpriteAtlas"="False" }
        Cull Off ZWrite Off ZTest LEqual Blend Off

        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex FieldVert
            #pragma fragment SunwindFragment
            #include "../Background/ChapterBackgroundCommon.cginc"
            #include "../Background/ChapterMotionAtlas.cginc"
            #include "EndlessPassage.cginc"

            // 遮罩沿用原画坐标，地貌编号选择序列图的一个通道。
            sampler2D _MotionMask;
            float _Landscape;

            // 两帧坐标都是原画 UV 的仿射变换，只在四个顶点做寻址。
            struct FieldInput
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                float4 frames : TEXCOORD1;
                half4 weights : TEXCOORD2;
                fixed4 color : COLOR;
            };

            // 先画写深度的棋盘，背景在其后接受深度测试；帧游标跟随换景和战斗共用的表现时钟。
            FieldInput FieldVert(ChapterVertex v)
            {
                FieldInput o;
                o.position = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.color = v.color;
                float cursor = ChapterMotionCursor(ChapterClock());
                float frame = floor(cursor);
                o.frames.xy = ChapterMotionUv(v.uv, frame);
                o.frames.zw = ChapterMotionUv(v.uv, frame < 23 ? frame + 1 : 0);
                o.weights = half4(saturate(1 - abs(_Landscape - float3(0,1,2))), frac(cursor));
                return o;
            }

            // 相邻帧插值后只做一次原画偏移和受光。棋盘已遮住内部，边界仍由 ChapterArt 收束。
            fixed4 SunwindFragment(FieldInput i) : SV_Target
            {
                // 静态档只采一次地貌原画，跳过两帧波形、遮罩和受光计算。
                UNITY_BRANCH if (_Strength <= 0)
                {
                    return fixed4(ChapterArt(i.uv, float2(0, 0), 0) * i.color.rgb, 1);
                }
                half3 first = tex2D(_MotionBake, i.frames.xy).rgb;
                half3 second = tex2D(_MotionBake, i.frames.zw).rgb;
                half3 land = i.weights.xyz;
                half wave = dot(lerp(first, second, i.weights.w), land) * 2 - 1;
                half3 mask = tex2D(_MotionMask, i.uv).rgb;
                half impulse = _Passage.z * (1 - _Passage.w);
                half amount = saturate(_Strength) * _MotionBakeEnabled * (1 + 1.35 * impulse);
                half2 direction = land.x * half2(-.010,.006) + land.y * half2(.004,.003)
                    + land.z * half2(.0034,-.010);
                half movement = mask.r + land.x * mask.b * .65;
                half2 warp = direction * movement * wave;
                warp.x += .012 * impulse * saturate(1 - abs(_Passage.y - 1)) * wave;
                half3 art = ChapterArt(i.uv, warp, amount);
                half crest = smoothstep(.37,.94,wave);
                half light = dot(land, half3(.12 + .20*mask.g, .19*mask.g + .12*mask.b,
                    .36*mask.r + .28*mask.b));
                half3 tint = land.x*half3(1,.81,.26) + land.y*half3(1,.68,.31) + land.z*half3(.92,1,1);
                art *= 1 - .105 * saturate(-wave) * movement * amount;
                return fixed4(lerp(art, tint, saturate(light * crest * amount)) * i.color.rgb, 1);
            }
            ENDCG
        }
    }
    Fallback Off
}
