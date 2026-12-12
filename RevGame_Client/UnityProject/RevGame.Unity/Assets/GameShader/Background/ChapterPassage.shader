// 远征翻篇。旧章取自棋盘相机，透明部分直接露出下一章仍在运动的真实世界。
// 纸边、翻动的碎片和新章星尘都用同一个到达函数，画面暂停或掉帧时也不会各走各的。
Shader "RevGame/Background/ChapterPassage"
{
    Properties
    {
        [NoScaleOffset] _Previous ("上一章实时棋格与背景", 2D) = "black" {}
        [NoScaleOffset] _Foreground ("上一章棋子与前景", 2D) = "black" {}
        _Progress ("翻篇进度", Range(0,1)) = 0
        _BoardRect ("实际棋盘左下角和宽高", Vector) = (.27,.02,.46,.82)
        _Aspect ("当前画幅宽高比", Float) = 1.777778
        _BloomColor ("新章的碎光", Color) = (.40,.96,.90,1)
        _PaperColor ("旧章的纸背", Color) = (1,.78,.32,1)
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Overlay" "IgnoreProjector"="True" }
        Cull Off ZWrite Off ZTest Always
        Blend One OneMinusSrcAlpha
        ColorMask RGB

        CGINCLUDE
        #include "UnityCG.cginc"
        sampler2D _Previous;
        sampler2D _Foreground;
        float4 _BoardRect;
        float4 _Population; // 整幅槽数、每格追加槽数、棋盘边长，由网格的实际容量提供。
        float _Progress, _Aspect;
        half4 _BloomColor, _PaperColor;

        // 旧战场前景已在透明底上混合，颜色包含透明度。纸面和飞出的碎片取同一时刻的底图。
        float3 PreviousColor(float2 uv)
        {
            float4 foreground = tex2Dlod(_Foreground, float4(uv,0,0));
            float3 scenery = tex2Dlod(_Previous, float4(uv,0,0)).rgb;
            return foreground.rgb + scenery * (1 - foreground.a);
        }

        // 四角和实例编号写在同一个只读网格中，无需逐帧更新顶点或创建粒子对象。
        struct InputVertex
        {
            float4 vertex : POSITION;
        };

        // 用左下角为原点的坐标绘制。离屏渲染跟随 Unity 本次相机的投影方向。
        float4 ToClip(float2 uv)
        {
            return float4((uv * 2 - 1) * float2(1, _ProjectionParams.x), 0, 1);
        }

        // 固定种子生成三份随机量。同一碎片四个顶点始终拿到相同的速度和翻转相位。
        float3 Seed(float2 cell)
        {
            float3 h = frac(cell.xyx * float3(.1031,.1030,.0973));
            h += dot(h, h.yzx + 33.33);
            return frac((h.xxy + h.yzz) * h.zyx);
        }

        // 让前缘的中段略快，起落段留出空间让最后一批碎片飞出画面。
        float Travel()
        {
            float t = _Progress;
            return lerp(-.118, 1.23, t - .029 * sin(6.2831853 * t));
        }

        // 大尺度褶皱决定风的方向，小尺度起伏让纸张撕口错落。所有长度以画面高度为单位。
        float Fold(float2 uv)
        {
            float y = uv.y;
            return (y - .5) * .123 + .068 * sin(7.9*y + uv.x*4.5)
                + .024 * sin(19.3*y - uv.x*6.2) + .009 * sin(47*y + uv.x*9);
        }

        // 负值在旧景一侧。格内以中心时刻为主，保留一部分横向推进，使相邻格有连续的交叠。
        float Arrival(float2 uv, out float onBoard, out float2 local)
        {
            float2 grid = (uv - _BoardRect.xy) / _BoardRect.zw * _Population.z;
            float2 cell = floor(grid);
            local = frac(grid) - .5;
            onBoard = step(0, min(grid.x, grid.y)) * (1 - step(_Population.z, max(grid.x, grid.y)));
            float2 center = _BoardRect.xy + (cell + .5) * (_BoardRect.zw / _Population.z);
            float2 at = lerp(uv, center, .60 * onBoard);
            return (Travel() - at.x) * _Aspect + Fold(at);
        }

        // 两层连续噪声只在消散窄带取样。纹理保持在画上，边沿往前推进时才露出来。
        float PaperNoise(float2 p)
        {
            float2 k = floor(p), f = frac(p);
            f = f * f * (3 - 2*f);
            float2 a = float2(Seed(k).x, Seed(k + float2(1,0)).x);
            float2 b = float2(Seed(k + float2(0,1)).x, Seed(k + 1).x);
            float2 row = lerp(a,b,f.y);
            return lerp(row.x,row.y,f.x) - .5;
        }
        ENDCG

        // 旧景先出现细碎的金色撕口，透光处叠一层新章主题色。格缘在同一时刻被逐个点亮。
        Pass
        {
            Name "Paper"
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex PaperVertex
            #pragma fragment PaperFragment

            struct PaperVaryings
            {
                float4 vertex : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            // 把四角按原始相机画幅铺满，画面全程不裁切拉伸。
            PaperVaryings PaperVertex(InputVertex input)
            {
                PaperVaryings o;
                o.uv = input.vertex.xy * .5 + .5;
                o.vertex = ToClip(o.uv);
                return o;
            }

            // 输出预乘透明色。前缘经过后完全交还实际相机，避免给新画面留下一层灰雾。
            half4 PaperFragment(PaperVaryings i) : SV_Target
            {
                float2 uv = i.uv;
                float phase = Travel();
                UNITY_BRANCH if (uv.x > phase + .27 / _Aspect || _Progress <= 0)
                {
                    return half4(PreviousColor(uv), 1);
                }
                UNITY_BRANCH if (uv.x < phase - .32 / _Aspect || _Progress >= 1)
                {
                    return 0;
                }

                float board;
                float2 local;
                float d = Arrival(uv, board, local);
                float2 plane = uv * float2(_Aspect,1);
                float fiber = PaperNoise(plane * float2(51,105));
                float tear = .037 * PaperNoise(plane * float2(12,29)) + .018 * fiber;
                float tooth = Seed(floor(plane * float2(220,335))).x - .5;
                // 将细纸纹留在边缘。棋盘上以每格的光边和材质渐变为主，保持九路轮廓可读。
                float sd = d + (tear + .007 * tooth) * (1 - .65 * board);
                float softness = lerp(.009, .069, board);
                float old = 1 - smoothstep(-softness, softness, sd);
                float hair = 1 - smoothstep(.0009, .0041, abs(sd + .002));
                float warm = exp2(-abs(sd + .006) * 56);
                float cool = exp2(-abs(sd - .019) * 29);
                float rim = max(abs(local.x), abs(local.y));
                float tileEdge = 1 - smoothstep(.008, .042, abs(rim - .447));
                float trace = board * tileEdge * (1 - smoothstep(.025, .151, abs(d - .019)));
                float fleck = smoothstep(.14, .41, fiber + tooth*.42);
                float glow = saturate(.86 * hair + .28 * warm + .58 * trace + fleck * warm * .8);
                float3 paper = PreviousColor(uv);
                float3 warmColor = lerp(_PaperColor.rgb, float3(1,.98,.83), hair);
                float3 edgeColor = lerp(warmColor, _BloomColor.rgb, smoothstep(.001,.036,sd));
                float shade = exp2(-abs(sd - .011) * 93) * .43;
                float alpha = old + (1 - old) * saturate(shade + glow + .13 * cool);
                float3 rgb = paper * old * (1 - glow) + edgeColor * glow;
                rgb += (.19 * cool + .22 * trace) * _BloomColor.rgb + .24 * warm * _PaperColor.rgb;
                return half4(rgb, alpha);
            }
            ENDCG
        }

        // 一次提交全部碎片。纸屑取样原位真实色彩，翻面露出暖金纸背，新章碎光向落点聚合。
        Pass
        {
            Name "Leaves"
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex LeafVertex
            #pragma fragment LeafFragment

            struct LeafVaryings
            {
                float4 vertex : SV_POSITION;
                float4 uv : TEXCOORD0;       // 局部轮廓和旧画面采样点。
                float4 paint : TEXCOORD1;    // 类型、随机切角、纸背亮度及透明度。
                float2 shine : TEXCOORD2;    // 闪烁强度和反面标记。
            };

            // 按层分布起点。格面另有独立的发射点，随实际棋盘安全区调整。
            LeafVaryings LeafVertex(InputVertex input)
            {
                LeafVaryings o = (LeafVaryings)0;
                float index = input.vertex.z;
                float2 corner = input.vertex.xy;
                float3 random = Seed(float2(index,13));
                float3 more = Seed(float2(23,index + 37));
                float2 origin = random.xy;
                float isTile = step(_Population.x, index);
                if (isTile > .5)
                {
                    float cell = floor((index - _Population.x) / _Population.y);
                    float2 grid = float2(fmod(cell,_Population.z),floor(cell / _Population.z));
                    origin = _BoardRect.xy + (grid + .07 + .86 * random.xy) * _BoardRect.zw / _Population.z;
                }
                float board;
                float2 local;
                float distance = Arrival(origin,board,local);
                float incoming = step(.65, more.x);
                float star = step(.939, more.x);
                float ribbon = step(.989, more.x);
                float scatter = (.66 * random.z + .34 * more.z - .5);
                float age = distance + scatter * .081;
                // 碎屑在旧景边缘展开，细光片从风尾滑入新景。末端提早收光，不在画面边缘截断。
                float life = lerp(.26, .66, more.y) * lerp(1, .78, isTile);
                float u = (age + lerp(.018,.087,incoming)) / life;
                if (u <= 0 || u >= 1 || _Progress <= 0 || _Progress >= 1)
                {
                    // 同一个实例的四角一起退化，静止区域不触发片元采样。
                    o.vertex = float4(2,2,0,1);
                    return o;
                }
                float3 shapeSeed = Seed(float2(index, 85));
                float a = 6.2831853 * shapeSeed.x;
                float curl = sin(origin.y * 12 + origin.x * 7) * .087;
                float spin = a + (shapeSeed.z - .5) * 10 * u;
                float lift = sin(u * 3.1415926);
                float2 gust = float2(.095 + .48 * shapeSeed.y, .052 + .22 * random.z + curl);
                float2 flutter = float2(.029 * sin(a + 6*u), .052 * sin(a + 4*u)) * lift;
                float2 drift = gust * (u * (1.12 - .12*u)) + flutter;
                drift.y -= .11 * (1 - more.z) * u * u;
                float2 settle = float2(-.08 - .11 * more.y, .12 * (random.z - .39) + curl) * (1-u)*(1-u) + flutter * .67;
                float2 offset = lerp(drift, settle, incoming) * lerp(1, .56, isTile);
                float face = cos(a + (5 + 6 * random.z)*u);
                float size = .0020 + .0145 * pow(more.z, 3.6);
                size *= lerp(1, .54, incoming) * lerp(1, .85, isTile);
                size *= lerp(1, .2, smoothstep(.27, 1, u));
                float2 shape = corner * float2(.85 + .50 * more.y, (1.22 - .48 * shapeSeed.z) * (.27 + .73 * abs(face)));
                // 少量四角星点缀新景，给散开的纸片一个明晰的收尾。
                if (star > .5)
                {
                    spin = .26 * sin(a + u * 4);
                    shape = corner;
                    size = (.004 + .012 * more.y) * lift;
                }
                // 最亮的一小部分化作随气流收尖的细线，画出风掠过棋盘的弧度。
                if (ribbon > .5)
                {
                    spin = .11 + curl * 1.7 + .28 * sin(a + u * 3);
                    shape = corner * float2(1, .18);
                    size = (.041 + .049 * more.y) * lift;
                }
                float s,c;
                sincos(spin,s,c);
                float2 rotated = float2(c * shape.x - s * shape.y, s * shape.x + c * shape.y);
                float2 metric = float2(1/_Aspect,1);
                float2 uv = origin + (offset + size * rotated) * metric;
                float alpha = smoothstep(0,.12,u) * (1 - smoothstep(.47,1,u));
                alpha *= smoothstep(0,.07,_Progress) * (1 - smoothstep(.87,1,_Progress));
                o.vertex = ToClip(uv);
                o.uv = float4(corner,origin + corner * metric * size);
                o.paint = float4(incoming + star + ribbon, random.z, abs(face), alpha);
                o.shine = float2(.5 + .5 * cos(spin*2), smoothstep(-.28,.28,face));
                return o;
            }

            // 随机削去对角，保留亮纸边和薄暗面。星屑以软光结束，颜色来自进入的章节。
            half4 LeafFragment(LeafVaryings i) : SV_Target
            {
                float2 p = i.uv.xy;
                float2 ab = abs(p);
                float opacity = i.paint.w;
                float brightness = i.shine.x;
                UNITY_BRANCH if (i.paint.x > 2.5)
                {
                    float sweep = 1 - p.x * p.x;
                    float bend = (.37 + i.paint.y * .39) * sweep;
                    float curve = abs(p.y - bend + .34);
                    float dash = (1 - smoothstep(.016, .14, curve)) * sweep * (.34 + .50 * brightness);
                    float echo = .31 * (1 - smoothstep(.02, .16, abs(p.y - bend * .8 + .57))) * sweep;
                    float light = (dash + echo) * opacity;
                    return half4(lerp(_BloomColor.rgb, 1, .55) * light, .45 * light);
                }
                UNITY_BRANCH if (i.paint.x > 1.5)
                {
                    float radial = dot(p,p);
                    float sparkle = saturate(1 - ab.x*ab.y*42 - radial);
                    float light = sparkle * sparkle + .32 * exp2(-5 * radial);
                    return half4(lerp(_BloomColor.rgb, 1, sparkle) * light * opacity, .22 * light * opacity);
                }
                float cut = i.paint.y;
                // 缺角大小与尖端倾角分别变化，减少平行长条，保留薄片翻面的强弱节奏。
                float edge = max(ab.x, ab.y);
                edge = max(edge, dot(p, float2(.58 + .32 * cut, .71)) + .30);
                edge = max(edge, dot(p, float2(-.64, -.92)) + .12 + cut*.29);
                edge = max(edge, dot(p, float2(-.88, .32 + .52*cut)) + .14);
                edge = max(edge, dot(p, float2(.92, -.28 - .45 * cut)) + .11);
                float aa = clamp(fwidth(edge), .045, .48);
                float coverage = 1 - smoothstep(1-aa,1,edge);
                float rim = smoothstep(.66-aa*.3, .94, edge);
                float3 ink = PreviousColor(i.uv.zw);
                float3 front = lerp(ink, _PaperColor.rgb, .035 + brightness*.12);
                float3 back = lerp(_PaperColor.rgb*.78, float3(1,.98,.78), brightness);
                float3 paper = lerp(front, back, i.shine.y * .70);
                paper *= (.75 + .36 * i.paint.z) * (.84 + .25 * step(p.x*.42, p.y));
                paper = lerp(paper, p.y > 0 ? float3(1,.95,.67) : ink*.28, .68 * rim);
                float3 fresh = lerp(_BloomColor.rgb, float3(1,1,.9), brightness * .85);
                float3 rgb = lerp(paper, fresh, step(.5,i.paint.x));
                opacity *= coverage;
                return half4(rgb * opacity, opacity);
            }
            ENDCG
        }
    }
}
