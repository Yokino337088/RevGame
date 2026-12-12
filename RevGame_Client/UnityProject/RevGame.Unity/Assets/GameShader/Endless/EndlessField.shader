Shader "RevGame/Endless/SunwindBackdrop"
{
    Properties
    {
        _ChapterTex ("无尽战场原画（sRGB）", 2D) = "white" {}
        [Enum(Wheat,0,Mesa,1,Shoal,2)] _Landscape ("地貌", Float) = 0
        // 线性 RGB 分别控制主位移、局部受光和近景细节，通道含义见各地形函数。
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
        [HideInInspector] _BakeTime ("烘焙采样秒数，负数为正式输出", Float) = -1
        [HideInInspector] _MotionBakeEnabled ("0 实时，1 播放预烘光场", Float) = 0
        [HideInInspector] _MotionBakeSpeed ("制作时光场倍率", Float) = 1
    }

    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Opaque" "CanUseSpriteAtlas"="False" }
        Cull Off ZWrite Off ZTest LEqual Blend Off

        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex ChapterVert
            #pragma fragment SunwindFragment
            #include "../Background/ChapterBackgroundCommon.cginc"
            #include "../Background/ChapterMotionAtlas.cginc"
            #include "EndlessPassage.cginc"

            // 原画与三通道遮罩共用面片 UV。烘图只保存光场，贴图的细轮廓始终在正式分辨率读取。
            sampler2D _MotionMask;
            // 编辑器工具传非负秒数时，每个像素输出裸光场。
            float _BakeTime;
            // 材质确定地貌，同一次绘制的分支一致。
            float _Landscape;

            // 6 秒由严格周期的相位驱动，既可供实时对照，也可直接作为烘焙输入。
            // R 是奔跑的栏沿金光，G 是层叠风纹，B 是散射中的暖阳强度。
            float3 SunwindFields(float2 uv, float seconds)
            {
                float phase = frac((seconds - 8.0) / 6.0) * 6.2831853;
                float2 drift = float2(cos(phase), sin(phase));
                float swell = ChapterNoise(uv * float2(8.2, 5.6) + drift * 0.42);
                float detail = ChapterNoise(uv * float2(15.4, 10.2) - drift.yx * 0.28 + swell);
                float breeze = sin(uv.y * 31.0 + uv.x * 12.0 - phase + swell * 2.1);
                float wake = sin(uv.y * 48.0 - uv.x * 14.0 + phase + detail * 2.0);
                float mist = smoothstep(0.17, 0.87, 0.46 + breeze * 0.21 + wake * 0.09 + (swell - 0.5) * 0.41);

                float lane = frac(uv.x * 0.87 + (uv.x - 0.5) * uv.y * 0.28 - phase * 0.15915494);
                float spark = smoothstep(0.0, 0.032, lane) * (1.0 - smoothstep(0.065, 0.23, lane));
                float sunFan = (uv.x - (1.0 - uv.y) * 0.28) / (1.1 - uv.y);
                float lightBand = cos(sunFan * 16.0 + swell * 0.65 + drift.y * 0.42);
                float light = smoothstep(0.03, 0.94, lightBand) * (0.51 + detail * 0.49);
                return saturate(float3(spark * spark, mist, light));
            }

            // 麦谷：不同宽度的风带扫过麦田，粗穗在风带过后继续回摆。R 田面，G 麦芒，B 近景穗头。
            float3 WheatField(float2 uv, float t, float3 m, float3 f, float strength)
            {
                float drift = uv.x * 13.0 - uv.y * 8.0 - t * 2.15;
                float gust = sin(drift + 1.9 * f.g + .6 * sin(uv.y * 13.0 + t * .72));
                float tips = sin(uv.x * 32.0 + uv.y * 16.0 - t * 3.25 + f.b * 1.4);
                float bend = (.68 * gust + .32 * tips) * m.r + m.b * (.65 * gust + .55 * sin(6.2 * uv.x - t * 3.1));
                float2 offset = float2(-.010 * bend, .0045 * bend + .0035 * gust * m.r);
                float3 art = ChapterArt(uv, offset, strength);
                float shine = smoothstep(.52, .99, gust) * (.35 + .65 * m.g);
                float sun = (.14 * f.r + .32 * shine + .12 * m.b * saturate(tips)) * strength;
                art *= 1 - .135 * strength * saturate(-gust) * m.r;
                return art + (1 - art) * float3(1, .81, .26) * sun;
            }

            // 赤岩：受热空气上升，双频纹路横向游动。R 热区，G 两道沙槽，B 赤岩受光。
            float3 MesaHeat(float2 uv, float t, float3 m, float3 f, float strength)
            {
                float heat = sin(uv.y * 116 - t * 5.8 + uv.x * 11 + f.g * 9);
                float ripple = sin(uv.x * 83 + uv.y * 48 - t * 3.9 + 2.6 * heat + f.b * 6);
                float2 warp = float2(.0027 * heat + .0017 * ripple, .0035 * ripple + .002 * heat);
                float3 rock = ChapterArt(uv, warp * m.r, strength);
                float dust = sin(uv.x * 9 - uv.y * 23 - t * 2.1 + 4.1 * f.g);
                float veil = m.g * smoothstep(-.26, 1, dust) * (.12 + .32 * f.b);
                float glint = m.b * (.15 * f.r + .09 * f.b);
                return lerp(rock, float3(1,.68,.31), veil * strength) + float3(1,.43,.10) * glint * strength;
            }

            // 琉璃海：宽缓的浅水涌浪，前沿卷白、后侧回流。R 水深，G 水下沙脊，B 原画的稀疏白线。
            float3 ShoalTide(float2 uv, float t, float3 m, float3 f, float strength)
            {
                float swell = uv.y * 12.4 - uv.x * 5.6 - t * 1.56 + .78 * sin(uv.x * 8 + .56 * t) + .85 * f.g;
                float current = sin(swell);
                float backwash = sin(uv.x * 19 + uv.y * 31 + t * 1.78 + 2.0 * f.b);
                float2 direction = float2(.0034, -.010);
                float2 warp = direction * (current + .27 * backwash) + float2(-.0021,.0016) * backwash;
                float3 art = ChapterArt(uv, warp * m.r, strength);
                float crest = smoothstep(.84, .999, current) * (.28 + .72 * smoothstep(.18,.86,f.g));
                float glint = m.b * (.35 + .65 * sin(t * 2.4 + uv.x * 33 + f.g * 5));
                float3 water = float3(.09,.61,.72);
                art = lerp(art, water, saturate(-current) * (.11 + .16 * m.g) * strength);
                float foam = (.36 * crest * m.r + .07 * m.g * f.b + .36 * saturate(glint)) * strength;
                return lerp(art, float3(.92,1,1), foam);
            }

            // 共用两帧低频扰动和棋盘保护，原画仅在选中的地形里采一次，避免叠出双边。
            fixed4 SunwindFragment(ChapterFragment input) : SV_Target
            {
                float2 uv = saturate(input.uv);
                [branch] if (_BakeTime >= 0.0)
                {
                    return fixed4(SunwindFields(uv, _BakeTime), 1.0);
                }

                float time = ChapterClock();
                half3 fields;
                [branch] if (_MotionBakeEnabled > 0.5)
                {
                    fields = SampleChapterMotion(uv, ChapterMotionCursor(time)).rgb;
                }
                else
                {
                    fields = SunwindFields(uv, time);
                }

                half3 mask = tex2D(_MotionMask, uv).rgb;
                float impulse = _Passage.z * (1 - _Passage.w);
                float strength = ChapterAmount(input) * (1 + 1.35 * impulse);
                // 热流先抵达旧场地，卷起热尘时把底图也扭动起来。
                if (impulse > 0 && abs(_Passage.y - 1) < .5)
                {
                    float heat = sin(uv.y * 86 - time * 8 + 7 * fields.g);
                    uv.x += heat * impulse * .012 * smoothstep(0,.12,min(uv.x,1-uv.x));
                }
                float3 color;
                UNITY_BRANCH if (_Landscape < .5)
                {
                    color = WheatField(uv, time, mask, fields, strength);
                }
                else if (_Landscape < 1.5)
                {
                    color = MesaHeat(uv, time, mask, fields, strength);
                }
                else
                {
                    color = ShoalTide(uv, time, mask, fields, strength);
                }
                return fixed4(saturate(color) * input.color.rgb, 1.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
