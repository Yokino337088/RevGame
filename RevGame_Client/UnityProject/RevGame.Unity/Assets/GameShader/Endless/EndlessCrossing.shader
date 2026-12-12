// 只在击破领主后短暂开启。前缘是两层不同速度的手绘浪头，退场轮廓与场地换色共用方向。
Shader "RevGame/Endless/LandCrossing"
{
    Properties
    {
        [PerRendererData] _MainTex ("本次手绘浪头 RGBA", 2D) = "white" {}
        [HideInInspector] _Passage ("出发地、目的地、卷入和揭幕",Vector)=(0,0,0,0)
    }
    SubShader
    {
        Tags { "Queue"="Overlay" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZTest Always ZWrite Off Cull Off
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            #include "EndlessPassage.cginc"
            sampler2D _MainTex;
            struct Varyings
            {
                float4 pos : SV_POSITION;
                float4 projected : TEXCOORD0;
                fixed4 tint : COLOR;
            };

            // 用全屏比例控制运动，避免 RawImage 的画幅裁切令超宽屏玩家错过揭幕起点。
            Varyings vert(appdata_full v)
            {
                Varyings o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.projected = ComputeScreenPos(o.pos);
                o.tint = v.color;
                return o;
            }

            // 空间种子只取自格号，粒子的轨迹随序列进度连续推进。
            float2 WindSeed(float2 id)
            {
                float3 h = frac(id.xyx * float3(.1031,.1030,.0973));
                h += dot(h, h.yzx + 33.33);
                return frac((h.xx + h.yz) * h.zy);
            }

            // 两层带随机初相的漂浮物。麦粒随风翻转，沙砾被热柱托起，水珠顺浪尖抛起再回落。
            float Flecks(float2 uv, float travel, float theme, float density)
            {
                float2 wind = theme < .5 ? float2(.54,.46) : theme < 1.5 ? float2(.20,.86) : float2(-.26,.71);
                float2 plane = (uv - travel * wind) * float2(_ScreenParams.x / _ScreenParams.y,1) * density;
                float2 seed = WindSeed(floor(plane));
                float phase = (seed.x + seed.y) * 6.283 + travel * 8;
                float2 p = frac(plane) - .18 - .64 * seed;
                p += .076 * float2(sin(phase), cos(phase * 1.7));
                float c = cos(phase);
                float s = sin(phase);
                p = float2(c * p.x - s * p.y, c * p.y + s * p.x);
                float size = .023 + .067 * seed.x;
                float d;
                if (theme < .5)
                {
                    d = length(p * float2(.75,2.3)) + abs(p.x) * .22;
                }
                else if (theme < 1.5)
                {
                    d = abs(p.x) + abs(p.y) * 1.7;
                }
                else
                {
                    d = abs(length(p) - size * .61) * 2.3;
                }
                return (1 - smoothstep(size * .60,size,d)) * (.5 + .5 * cos(phase));
            }

            // 不透明画幅以外的部分显式留空，顶边的透明缺口不会因 Clamp 拉出长竖线。
            float4 PaintedFront(float2 uv)
            {
                float4 paint = tex2D(_MainTex, saturate(uv));
                paint.a *= 1 - smoothstep(.976,1,uv.y);
                return paint;
            }

            // 画面从下向上卷入，揭幕从目标地貌自己的起点出发。满屏点的覆盖率与纹理透明度无关。
            float4 frag(Varyings i) : SV_Target
            {
                float2 uv = i.projected.xy / i.projected.w;
                float theme = _Passage.y;
                float reach = _Passage.z;
                float reveal = _Passage.w;
                float travel = reach + reveal;
                float clock = travel * 4.8;
                float attack = 4 * reach * (1 - reach);
                float exitFlow = reveal * (1 - reveal) * 4;
                float2 p = uv - .5;
                // 高潮稍微推近，在浪尖经过画心时按原画比例展开，减少穗头与卷浪的纵向拉伸。
                float aspect = _ScreenParams.x / max(_ScreenParams.y,1.0);
                float span = .59 + .21 * attack;
                float width = min(.88, span * aspect * .5625 + .085);
                float2 uvArt = float2(.5 + p.x * width, .055 + span * uv.y + pow(saturate(1 - reach),1.42) * 1.13);
                float2 motion;
                float3 glint;
                float3 shade;
                float edge;
                if (theme < .5)
                {
                    // 穗尖的弯曲比根部大。两层麦穗之间透出顺风移动的窄金带。
                    float bend = sin(uv.x * 9 - 2*clock + uv.y * 3);
                    motion = float2(.027 * bend * uvArt.y + .035 * cos(clock), .030 * bend + .165 * p.x * attack);
                    glint = float3(1,.83,.30);
                    shade = float3(.98,.48,.085);
                    edge = .035 * sin(uv.y * 15 + clock) + .019 * sin(uv.y * 42 - clock * 2);
                }
                else if (theme < 1.5)
                {
                    // 主气柱上升，细层横向错动，热尘由棋心附近向外散开。
                    float shimmer = sin(uv.y * 46 - clock * 3 + sin(uv.x * 14 + clock));
                    motion = float2(.0065 * shimmer + .028 * sin(uv.y * 8 - clock), .031 * sin(uv.x * 13 - clock) + attack * (.23 * abs(p.x) - .08));
                    glint = float3(1,.65,.16);
                    shade = float3(.77,.205,.04);
                    edge = .044 * sin(uv.x * 24 + clock * 2 + uv.y * 9) + .016 * shimmer;
                }
                else
                {
                    // 涌浪迎面扑来，飞沫抢先越过主浪，尾部带着两道不同弧度的白沫退去。
                    float roll = sin(uv.x * 8.3 - clock * 1.6 + uv.y * 2);
                    motion = float2(.035 * cos(clock - uv.y * 4) + .015 * roll, .041 * roll - .09 * attack * p.x);
                    glint = float3(.62,.99,1);
                    shade = float3(.035,.54,.79);
                    edge = .038 * sin(uv.x * 17 - clock * 2 + roll) + .013 * sin(uv.x * 43 + clock);
                }
                uvArt += motion - float2(.012,.031) * reveal;
                float4 far = PaintedFront(float2(1 - uvArt.x + motion.x * .44, uvArt.y - .118 * attack - .056));
                float4 near = PaintedFront(uvArt);
                // 后景压暗、前景提亮，沿途穿出纸面。闭合期间全画幅兜底，杜绝单帧露出旧地貌。
                float wave = max(near.a, far.a * .88);
                float3 pigment = lerp(lerp(shade,far.rgb * .75,far.a),near.rgb,near.a);
                float under = 1 - smoothstep(.52,.76,uvArt.y);
                float alpha = max(under,wave);
                float wake = LandWake(uv) + edge * exitFlow;
                float rim = 1 - smoothstep(.002,.044,abs(wake));
                float trail = 1 - smoothstep(.002,.016,abs(wake - .067 - edge * .65));
                float retreat = smoothstep(-.047,.048,wake);
                alpha = max(alpha,smoothstep(.86,.99,reach)) * (1 - retreat);
                float grain = Flecks(uv,travel,theme,9) + .70 * Flecks(uv.yx,travel*.72,theme,16);
                float strength = saturate(attack + exitFlow);
                float glitter = saturate(grain * strength);
                float blaze = (rim + .58 * trail) * exitFlow;
                float flash = smoothstep(.83,1,reach) * (1 - smoothstep(0,.34,reveal));
                float3 rgb = lerp(pigment,glint,.15 * flash);
                rgb = lerp(rgb,glint,saturate(blaze+glitter)) + (.35 * (glitter + blaze) + .17 * flash) * glint;
                alpha = max(alpha,saturate(glitter + blaze));
                return float4(saturate(rgb),alpha * smoothstep(0,.07,reach) * (1 - smoothstep(.92,1,reveal))) * i.tint;
            }
            ENDCG
        }
    }
    Fallback Off
}
