// 无尽棋盘：麦穗金箔、陶土岩纹和青釉水纹共用一块不透明九路面片。
//
// 【为什么单独写一个，而不是直接用 Chapter06_Temple】
// 六章棋盘是 81 个独立格子对象，每格一个 Sprite；无尽为了省绘制，整个棋盘只画一张面片，
// 所以这里把“当前在第几格”用 UV 算出来，再复用同样的图案公式。
//
// 【棋盘特效的数据从哪来】
// _CellFx[81]：每格亮度，C# 每帧上传。Boss 预警时格子持续发亮，命中时一闪再灭。
// _Shock：一道从命中点向外扩散的冲击波。两者都只影响画面，不参与任何伤害判定。
Shader "RevGame/Endless/StarGrid"
{
    Properties
    {
        [HideInInspector] _Clock("战斗时钟",Float)=0
        [HideInInspector] _Passage("前后地貌与卷入揭幕进度",Vector)=(0,0,0,1)
        [HideInInspector] _BoardRect("棋盘的实际屏幕矩形",Vector)=(.3,.15,.4,.7)
        [HideInInspector] _EffectTime("连续表现秒数",Float)=0
        [HideInInspector] _WarningLine("预警行",Float)=-10
        [HideInInspector] _Heart("棋心比例",Float)=1
        [HideInInspector] _SkillTint("技能主色",Color)=(1,.3,.2,1)
        _Ivory("象牙底色",Color)=(.95,.91,.81,1)
        _Gold("金线颜色",Color)=(.70,.51,.24,1)
        _Glow("圣辉颜色",Color)=(1,.80,.36,1)
    }
    SubShader
    {
        // 不透明、写深度：背景不会透过棋盘，也不需要混合，比半透明便宜。
        Tags { "Queue"="Geometry" "RenderType"="Opaque" }
        Blend Off Cull Off ZWrite On
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            #include "EndlessPassage.cginc"
            float _Clock, _EffectTime, _WarningLine, _Heart, _WarningMode;
            float4 _BoardRect;
            float4 _GateWarning, _BreakCell, _Shock;
            fixed4 _Ivory, _Gold, _Glow, _SkillTint;
            // 每格亮度，下标 = y * 9 + x，由 EndlessArena 写入。
            float _CellFx[81];
            struct v2f { float4 vertex:SV_POSITION; float2 uv:TEXCOORD0; };
            v2f vert(appdata_base v) { v2f o; o.vertex=UnityObjectToClipPos(v.vertex); o.uv=v.texcoord; return o; }

            // 画一条抗锯齿细线：距离 d 越接近 0 越亮，fwidth 让线宽不随分辨率抖动。
            float Thin(float d, float width) { return 1-smoothstep(width, width+max(fwidth(d),.002), abs(d)); }

            // 返回三个主题的权重，只有浪尾经过的一格需要混色。
            float3 LandWeights(float land)
            {
                return saturate(1 - abs(land - float3(0,1,2)));
            }

            // 以格心为到达点，向四角铺开，外侧一圈高光在落色之后散去。
            float3 TileFinish(float2 cell, float2 id, float2 p, float edge, float diamond, float rim, float grid)
            {
                float3 theme = LandWeights(_Passage.y);
                float flash = 0;
                float t = _EffectTime;
                UNITY_BRANCH if (_Passage.x != _Passage.y)
                {
                    float2 centre = _BoardRect.xy + (id + .5) * _BoardRect.zw / 9;
                    float wake = LandWake(centre) - .065 * length(p);
                    float fill = smoothstep(.018,.166,wake);
                    theme = lerp(LandWeights(_Passage.x), theme, fill);
                    flash = (1 - smoothstep(.00,.095,abs(wake - .106))) * (.27 + .60 * rim + .41 * diamond);
                    // 卷入时先让棋心点亮一层细金边，换色留到退场。
                    float signal = abs(length(id - 4) * .16 - _Passage.z * 1.18);
                    flash += .6 * rim * (1 - smoothstep(0,.24,signal)) * (1 - _Passage.w);
                }

                // 线性色值：深色勾缝、上沿受光和交点铆钉让格子在明暗背景上均清楚。
                float3 base = theme.x * float3(.96,.59,.165) + theme.y * float3(.87,.325,.126) + theme.z * float3(.17,.655,.695);
                float3 seam = theme.x * float3(.40,.164,.027) + theme.y * float3(.235,.054,.045) + theme.z * float3(.017,.18,.264);
                float3 enamel = theme.x * float3(1,.88,.465) + theme.y * float3(1,.64,.29) + theme.z * float3(.61,1,.95);
                float2 q = abs(p);
                float grain = sin(cell.x * 2.9 - cell.y * 2.1 + sin(cell.y * 3.6));
                float wave = sin(cell.y * 1.48 - cell.x * .74 - t * 1.9 + grain * .49);
                // 金麦两侧的穗粒、红砂折线和青瓷上的水环都固定在格内。
                float bud = frac((p.y + .25) * 6.0) - .5;
                float leaf = length(float2((q.x - .071 - bud * .09) * 1.5, bud * .1667));
                float wheat = (1 - smoothstep(.044,.070,leaf)) * (1 - smoothstep(.20,.275,q.y)) + diamond * .46;
                float rock = Thin(q.y - .095 - .62 * abs(q.x - .175),.011) * (1 - smoothstep(.22,.30,q.x));
                float ring = length(p);
                float tide = Thin(ring - .265 - .022 * wave,.010) * (.53 + .45 * sin(7 * p.x + t)) +
                    Thin(ring - .157 + .018 * wave,.009) * (.5 + .43 * cos(10 * p.y + t));
                float pattern = dot(theme,float3(wheat, rock * .74 + diamond * .69, tide));
                float shade = .955 + .12 * (p.y - p.x) + .028 * grain - .073 * fmod(id.x + id.y,2);
                float3 color = base * shade;
                // 格面留出柔软的色阶，斜向光晕经过时才点亮浅浮雕。铆钉下方压一圈投影。
                float gleam = smoothstep(.69,1,wave);
                color = lerp(color,enamel,(.29 + .20 * gleam) * pattern + .18 * gleam + .15 * rim);
                color *= 1 - .13 * smoothstep(.28,.45,edge);
                color *= 1 - .21 * rim * saturate((p.x - p.y) * 1.7);
                float inset = Thin(edge - .410, .0045);
                color = lerp(color,seam,.35 * inset + .92 * grid);
                float pinDistance = 1 - q.x - q.y;
                color = lerp(color,seam,1 - smoothstep(.085,.11,pinDistance));
                float pin = 1 - smoothstep(.058,.078,pinDistance);
                color = lerp(color,enamel,pin);
                color += enamel * (.12 * rim * saturate(1.8 * (p.y - p.x)) + .22 * Thin(edge - .456,.007));
                return lerp(color,float3(1,.963,.77),saturate(flash));
            }

            // 换色先于危险提示。棋心、门点、破眼和技能冲击仍然使用原战斗时钟。
            fixed4 frag(v2f i):SV_Target
            {
                float2 cell=i.uv*9;                 // 0~9 的棋盘坐标
                float2 id=floor(cell);              // 第几格
                float2 p=frac(cell)-.5;             // 格内坐标，格子中心是 (0,0)
                float t=_Clock;
                float diamond=Thin(abs(p.x)+abs(p.y)-.36,.005);                                // 菱形符文
                float edge=max(abs(p.x),abs(p.y));
                float grid=smoothstep(.465,.49,edge);                                          // 格线
                float rim=smoothstep(.38,.47,edge)*(1-grid);                                   // 格子边缘微光
                float3 color=TileFinish(cell,id,p,edge,diamond,rim,grid);

                // 中央棋心格：金色聚光，受伤时转红提示危险。
                float core=pow(saturate(1-length(cell-4.5)*1.1),2);
                color=lerp(color,float3(1,.80,.36),core*(.42+.08*sin(t*2)));
                color+=float3(1,.08,.02)*core*(1-step(.3,_Heart));

                // 门点预警、破眼预警：沿用原有的朱红色。
                float warn=1-step(.5,abs(id.y-_WarningLine));
                warn=max(warn,step(1.5,_WarningMode)*(1-step(.5,abs(id.x-_WarningLine))));
                float4 border=float4(1-step(1,cell.x),step(8,cell.x),1-step(1,cell.y),step(8,cell.y));
                warn=max(warn,saturate(dot(border,_GateWarning)));
                warn=max(warn,_BreakCell.z*(1-step(.5,length(id-_BreakCell.xy))));
                color=lerp(color,float3(.68,.12,.14),warn*(.48+.16*sin(t*7)));

                // Boss 技能：按格取亮度，再按技能主色染色。格子中间实、边缘亮，像六章的格面脉冲。
                int index=(int)clamp(id.y*9+id.x,0,80);
                float fx=_CellFx[index];
                if(fx>.001)
                {
                    float pulse=fx*(.72+.28*rim+.5*diamond);
                    color=lerp(color,_SkillTint.rgb,saturate(pulse*.72));
                    color+=_SkillTint.rgb*fx*fx*.45;
                }
                // 冲击波：半径随时间增大，亮度随时间减弱，从命中点扫过整个棋盘。
                float age=t-_Shock.z;
                if(age>=0&&age<.9)
                {
                    float wave=Thin(length(cell-(_Shock.xy+.5))-age*11,.32);
                    color+=_SkillTint.rgb*wave*(1-age/.9)*_Shock.w*.9;
                }
                return float4(color,1);
            }
            ENDCG
        }
    }
}
