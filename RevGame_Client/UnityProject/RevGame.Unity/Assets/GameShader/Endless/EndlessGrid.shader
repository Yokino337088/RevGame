// 无尽棋盘：麦穗金箔、陶土岩纹和青釉水纹共用一块不透明九路面片。
//
// 【为什么单独写一个，而不是直接用 Chapter06_Temple】
// 六章棋盘是 81 个独立格子对象，每格一个 Sprite；无尽为了省绘制，整个棋盘只画一张面片，
// 所以这里把“当前在第几格”用 UV 算出来，再读取对应的釉面贴图。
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
        _Tiles("麦穗、赤岩、潮汐格纹（线性）", 2D) = "white" {}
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
            // 共用一张三格纹理，不新增格子对象。
            sampler2D _Tiles;
            struct v2f
            {
                float4 vertex : SV_POSITION;
                float2 uv : TEXCOORD0;
                half3 pulse : TEXCOORD1;
            };

            // 棋心、红色预警和釉面呼吸只依赖时间，每个顶点各算一次。
            v2f vert(appdata_base v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord;
                o.pulse = half3(.42+.08*sin(_Clock*2), .48+.16*sin(_Clock*7), .035+.035*sin(_EffectTime*1.9));
                return o;
            }

            // 画一条抗锯齿细线：距离 d 越接近 0 越亮，fwidth 让线宽不随分辨率抖动。
            float Thin(float d, float width) { return 1-smoothstep(width, width+max(fwidth(d),.002), abs(d)); }

            // 每幅有效区域 192 像素，两侧均有四像素复制边，防止采到相邻主题。
            half3 ReadTile(float2 p, float theme)
            {
                float2 uv = ((p + .5) * 192 + 4 + float2(theme * 200, 0)) / float2(600,200);
                return tex2D(_Tiles, uv).rgb;
            }

            // 常态只取目标格纹。换景期间按浪头位置混合来源，再叠加动态战斗信息。
            half3 TileFinish(float2 id, float2 p, float diamond, float rim, half pulse)
            {
                half3 color = ReadTile(p, _Passage.y);
                float flash = 0;
                UNITY_BRANCH if (_Passage.x != _Passage.y)
                {
                    float2 centre = _BoardRect.xy + (id + .5) * _BoardRect.zw / 9;
                    float wake = LandWake(centre) - .065 * length(p);
                    float fill = smoothstep(.018,.166,wake);
                    color = lerp(ReadTile(p, _Passage.x), color, fill);
                    flash = (1 - smoothstep(.00,.095,abs(wake - .106))) * (.27 + .60 * rim + .41 * diamond);
                    // 卷入时先让棋心点亮一层细金边，换色留到退场。
                    float signal = abs(length(id - 4) * .16 - _Passage.z * 1.18);
                    flash += .6 * rim * (1 - smoothstep(0,.24,signal)) * (1 - _Passage.w);
                }

                color *= 1 - .072 * frac((id.x + id.y) * .5) * 2;
                color += (1 - color) * pulse * (.35 + rim);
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
                float3 color=TileFinish(id,p,diamond,rim,i.pulse.z);

                // 中央棋心格：金色聚光，受伤时转红提示危险。
                float core=pow(saturate(1-length(cell-4.5)*1.1),2);
                color=lerp(color,float3(1,.80,.36),core*i.pulse.x);
                color+=float3(1,.08,.02)*core*(1-step(.3,_Heart));

                // 门点预警、破眼预警：沿用原有的朱红色。
                float warn=1-step(.5,abs(id.y-_WarningLine));
                warn=max(warn,step(1.5,_WarningMode)*(1-step(.5,abs(id.x-_WarningLine))));
                float4 border=float4(1-step(1,cell.x),step(8,cell.x),1-step(1,cell.y),step(8,cell.y));
                warn=max(warn,saturate(dot(border,_GateWarning)));
                warn=max(warn,_BreakCell.z*(1-step(.5,length(id-_BreakCell.xy))));
                color=lerp(color,float3(.68,.12,.14),warn*i.pulse.y);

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
