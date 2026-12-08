Shader "RevGame/Endless/SunwindBackdrop"
{
    Properties
    {
        _ChapterTex ("晴风角斗场原画（sRGB）", 2D) = "white" {}
        // RGB 使用线性权重，分别框定栏沿、两侧风带和受光区域。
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

            // 原画与三通道遮罩共用面片 UV。烘图只保存光场，贴图的细轮廓始终在正式分辨率读取。
            sampler2D _MotionMask;
            // 编辑器工具传非负秒数时，每个像素输出裸光场。
            float _BakeTime;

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

            // 游戏主路径取两张小光场做时间插值，棋盘保护仍按实时相机投影计算。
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

                half3 art = tex2D(_ChapterTex, uv).rgb * _Tint.rgb;
                half3 mask = tex2D(_MotionMask, uv).rgb;
                half rail = mask.r * (0.07h + fields.r * 0.72h);
                half wind = mask.g * (0.065h + fields.g * 0.36h);
                half sun = mask.b * (0.04h + fields.b * 0.42h);
                half3 glow = _Accent.rgb * (rail + sun) + _Secondary.rgb * wind;
                half3 color = art + (1.0h - art) * glow * (half)ChapterAmount(input);
                return fixed4(saturate(color) * input.color.rgb, 1.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
