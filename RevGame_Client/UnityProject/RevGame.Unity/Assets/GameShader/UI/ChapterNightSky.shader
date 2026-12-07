Shader "RevGame/UI/ChapterNightSky"
{
    Properties
    {
        // uGUI 会给 Image 提交主纹理。背景只使用程序颜色，无需读取这张纹理。
        [PerRendererData] _MainTex ("UI Texture", 2D) = "white" {}
        // 底色和星云颜色在材质 Inspector 中以可见颜色编辑，着色时与 UI 在同一颜色空间合成。
        _NightColor ("夜空", Color) = (0.065, 0.087, 0.17, 1)
        _CloudColor ("青蓝星云", Color) = (0.16, 0.52, 0.78, 1)
        _VioletColor ("紫色星云", Color) = (0.34, 0.22, 0.67, 1)
        _Starlight ("流星金光", Color) = (1, 0.67, 0.32, 1)
        // 全场共用的运动倍率。时间由 Unity 提供，页面不需要逐帧提交材质属性。
        _FlowSpeed ("流动速度", Range(0, 1.6)) = 0.72
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" "PreviewType" = "Plane" }
        Cull Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"

            fixed4 _NightColor, _CloudColor, _VioletColor, _Starlight;
            float _FlowSpeed;

            struct AppData
            {
                // UI 图片的本地顶点和乘色。乘色的 Alpha 含面板的淡入淡出。
                float4 position : POSITION;
                fixed4 color : COLOR;
            };

            struct Interpolators
            {
                float4 position : SV_POSITION;
                // 齐次屏幕坐标，片元除以 w 后取完整视口的 0～1 坐标。
                float4 screen : TEXCOORD0;
                fixed4 color : COLOR;
            };

            // 背景不依赖 Sprite 的 UV，窗口比例变化时仍连续铺过画布。
            Interpolators Vert(AppData input)
            {
                Interpolators output;
                output.position = UnityObjectToClipPos(input.position);
                output.screen = ComputeScreenPos(output.position);
                output.color = input.color;
                return output;
            }

            // 用星格整数坐标生成稳定随机数。星点颜色和位置无需额外纹理。
            float Hash(float2 cell)
            {
                float3 value = frac(float3(cell.xyx) * float3(.1031, .11369, .13787));
                value += dot(value, value.yzx + 19.19);
                return frac((value.x + value.y) * value.z);
            }

            // 两次近似距离衰减形成核与软光。导数限制最薄线宽，避免随分辨率变化出现硬闪。
            half LightLine(float separation, float width)
            {
                float feather = max(width, fwidth(separation));
                return (half)(1.0 - smoothstep(0.0, feather, separation));
            }

            // 每格只绘制一颗随机偏移的星。大星有十字星芒，小星保持轻微呼吸。
            half Stars(float2 positionInSky, float density, float time, float threshold)
            {
                float2 grid = positionInSky * density;
                float2 cell = floor(grid);
                float seed = Hash(cell);
                float2 offset = float2(Hash(cell + 11.4), Hash(cell + 23.6)) * .72 + .14;
                float2 delta = abs(frac(grid) - offset);
                float radius = length(delta);
                // 星格边界会重置随机偏移。用已知像素宽度做抗锯齿，避免边界导数把单颗星拉成长线。
                float pixel = max(.009, density / max(_ScreenParams.y, 1.0));
                float coreWidth = lerp(.018, .065, seed);
                half core = (half)(1.0 - smoothstep(coreWidth, coreWidth + pixel, radius));
                half glow = (half)saturate(1.0 - radius * 5.7);
                half rays = (half)(1.0 - smoothstep(.009, .009 + pixel, min(delta.x, delta.y))) *
                    (half)saturate(1.0 - max(delta.x, delta.y) * 5.5);
                half pulse = (half)(.78 + .22 * sin(time * .66 + seed * 39.0));
                return (core + .24h * glow * glow + .16h * rays) * pulse * step(threshold, seed);
            }

            // 固定线与经过的热点共享椭圆轨道。trail 从热点沿轨道方向累积并衰减。
            half Orbit(float radius, float angle, float track, float phase, float lineWeight)
            {
                float separation = abs(radius - track);
                float offset = frac(angle - phase);
                // 环首和尾端都回到零，旋转经过角度接缝时不会出现突兀的切边。
                float trail = smoothstep(0.0, .025, offset) * (1.0 - smoothstep(.032, .19, offset));
                half center = LightLine(separation, .0026);
                half aura = (half)saturate(1.0 - separation * 22.0);
                return center * (half)(lineWeight + trail * trail * .83) + .31h * aura * aura * (half)trail;
            }

            // 根据寿命驱动边缘流星。软尾来自同一条线段，无粒子、屏幕采样或附加绘制。
            half Meteor(float2 positionInSky, float2 start, float2 path, float phase)
            {
                float travel = frac(phase);
                float2 head = start + path * travel;
                float2 direction = normalize(path);
                float2 relative = positionInSky - head;
                float trail = clamp(-dot(relative, direction), 0.0, .22);
                float separation = length(relative + direction * trail);
                half pulse = (half)(smoothstep(.08, .24, travel) * (1.0 - smoothstep(.62, .9, travel)));
                half outline = (half)saturate(1.0 - separation * 56.0);
                half body = LightLine(separation, .0036);
                return (body + outline * outline * .68h) * (half)saturate(1.0 - trail * 4.6) * pulse;
            }

            // 先铺低频夜空，再叠加两层流云、星点和边缘金色星轨。卡片所在区域有独立的亮度余量。
            fixed4 Frag(Interpolators input) : SV_Target
            {
                float2 uv = input.screen.xy / input.screen.w;
                float2 positionInSky = (uv - .5) * float2(_ScreenParams.x / _ScreenParams.y, 1.0);
                float time = _Time.y * _FlowSpeed;
                float angleWave = positionInSky.x * 4.0 - positionInSky.y * 2.7;
                float veil = positionInSky.y + .12 * sin(angleWave + time * .22) + .035 * sin(positionInSky.x * 13.0 - time * .31);
                float ridge = saturate(1.0 - abs(veil + positionInSky.x * .22 + .12) * 4.2);
                float echo = saturate(1.0 - abs(veil - positionInSky.x * .18 - .22) * 3.8);
                float edge = smoothstep(.22, .84, length(positionInSky * float2(1.0, 1.33)));
                float ripple = .67 + .33 * sin(positionInSky.x * 17.0 + veil * 18.0 - time * .58);
                float2 orbitPoint = float2(.94 * positionInSky.x - .34 * positionInSky.y, .34 * positionInSky.x + .94 * positionInSky.y);
                orbitPoint = (orbitPoint - float2(-.06, .08)) * float2(1.0, 1.83);
                float radius = length(orbitPoint);
                float angle = atan2(orbitPoint.y, orbitPoint.x + .00001) * .15915494 + .5;
                half chart = Orbit(radius, angle, .74, time * .034 + .13, .23) +
                    Orbit(radius, angle, .89, -time * .024 + .62, .17);
                half tracks = LightLine(abs(radius - 1.03), .002) * (half)step(.65, frac(angle * 43.0));
                half skyStars = Stars(positionInSky + float2(time * .0025, 0), 36, time, .90) * .58h +
                    Stars(positionInSky * .89 + float2(.27, time * -.004), 21, time + 3.0, .95) * .70h;
                half comets = Meteor(positionInSky, float2(.94, .52), float2(-.56, -.53), time * .23 + .21) +
                    Meteor(positionInSky, float2(-.53, .57), float2(-.37, -.63), time * .17 + .68);

                half3 color = _NightColor.rgb * (half)(.69 + .40 * edge + .17 * ripple);
                color += _CloudColor.rgb * (half)(ridge * ridge * ripple * (.056 + .24 * edge));
                color += _VioletColor.rgb * (half)(echo * echo * (.07 + .22 * edge));
                color += _CloudColor.rgb * skyStars * (half)(.31 + .52 * edge);
                color += _Starlight.rgb * (chart * (half)(.42 + .32 * edge) + tracks * .19h + comets);
                return fixed4(saturate(color * input.color.rgb), input.color.a);
            }
            ENDCG
        }
    }
}
