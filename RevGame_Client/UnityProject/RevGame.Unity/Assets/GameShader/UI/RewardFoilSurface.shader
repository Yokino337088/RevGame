Shader "RevGame/UI/RewardFoil"
{
    Properties
    {
        // 同一张封装图按三列两行取色。图案、文字和光泽分别控制。
        [PerRendererData] _MainTex ("袋面", 2D) = "white" {}
        _Crests ("奖励图标", 2D) = "black" {}
        _Cells ("左上角像素：包装 XY、图标 ZW", Vector) = (2,2,0,0)
        _Pose ("手势 XY、悬停、按压", Vector) = (0,0,0,0)
        _Phase ("光轴初相、撕口、封条透明度", Vector) = (0,0,1,0)
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "CanUseSpriteAtlas"="False" }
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
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            // 两张图都是独立纹理。禁止旋转、缩放切片或跨格取色。
            sampler2D _MainTex;
            sampler2D _Crests;
            // 来自单个袋子的材质副本，常量由换卡设置，手势只在变化时更新。
            float4 _Cells;
            float4 _Pose;
            float4 _Phase;
            float4 _ClipRect;

            // 顶点沿用画布空间，UV 从袋顶开始计，封条单独加两个单位以便识别。
            struct InputVertex
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            // 将转向、局部弧度和遮罩坐标从网格插值到袋面。
            struct OutputVertex
            {
                float4 clipPos : SV_POSITION;
                float4 uv : TEXCOORD0;
                float4 light : TEXCOORD1;
                float2 local : TEXCOORD2;
                half4 color : COLOR;
            };

            // 在顶点上旋转反光轴，静置时不需要主线程持续重建网格。
            OutputVertex Vert(InputVertex v)
            {
                OutputVertex o;
                o.local = v.vertex.xy;
                o.clipPos = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                float lid = step(1.5, v.uv.x);
                float2 uv = v.uv - float2(2.0 * lid, 0);
                float2 st = uv * 2.0 - 1.0;
                float2 delta = (_Pose.xy - st) * float2(.5, .82);
                float press = exp2(-42 * dot(delta,delta)) * _Pose.w;
                float2 normal = st * float2(.14,.07) + _Pose.xy * .39 - delta * press;
                float phase = _Time.y * .31 + _Phase.x;
                float angle = phase + .38 + _Pose.x * 1.23 - _Pose.y * .84;
                o.uv = float4(uv, lid, press);
                o.light = float4(cos(angle), sin(angle), sin(phase) * .28 + normal.x * .14, normal.y);
                return o;
            }

            // 带圆滑衰减的反射条。
            float Streak(float x, float width)
            {
                return rcp(1.0 + width*x*x);
            }

            // 独立合成图案与箔光，底部说明牌始终留在低反射区。
            half4 Frag(OutputVertex i) : SV_Target
            {
                float2 uv = i.uv.xy;
                float2 px = uv * float2(428,700);
                float2 sheet = (_Cells.xy + px) / float2(1296,1408);
                half4 paper = tex2D(_MainTex, float2(sheet.x,1-sheet.y));
                float2 symbol = (px - float2(214,261)) * .95 + 160;
                float2 sampleUV = (_Cells.zw + clamp(symbol,.5,319.5)) / 1600;
                half4 crest = tex2D(_Crests,float2(sampleUV.x,1-sampleUV.y));
                paper.rgb = lerp(paper.rgb,crest.rgb,crest.a);
                float2 ray = px - float2(214,264) + _Pose.xy * float2(32,29);
                float radius = max(.01,length(ray));
                float axis = dot(ray / radius, i.light.xy);
                float lobes = saturate(abs((4*axis*axis-3)*axis));
                float wide = pow(lobes,14);
                float sharp = wide*wide*wide*wide;
                float ripple = sin(radius*.209 + _Time.y*.62) + cos(radius*.133 - _Time.y*.48)*.78;
                float grooves = smoothstep(.25,.99,sin(radius*.795+ripple*.72+6*i.light.w+2*_Pose.x));
                float belt = smoothstep(62,149,radius)*(1-smoothstep(237,356,radius));
                float energy = (.57+.42*_Pose.z)*(1-.72*crest.a);
                float3 hue = .58+.42*cos(float3(0,2.0944,4.1888)+radius*.042+_Time.y*.84+_Pose.x*2.6+i.light.w*3);
                float3 light = float3(1,.95,.76)*(.34*wide+.4*sharp)*smoothstep(43,194,radius);
                light += lerp(float3(1,.95,.71),hue,.72)*belt*(.26*grooves+.04*max(0,ripple)+.17*wide*grooves);
                float x = uv.x+.28*(uv.y-.5)-.44-_Pose.x*.60+_Pose.y*.18+i.light.z;
                float sweep = Streak(x,150)*.22+Streak(x+.012,2250)*.44+Streak(x-.061,800)*.21;
                float side = Streak(x+.49,360)+Streak(x-.57,510);
                light = light * energy + (sweep*(.33+.52*_Pose.z)+side*(.13+.29*_Pose.z))*(.65+.35*hue)*(1-.64*crest.a);
                float seal = 1-smoothstep(.076,.086,min(uv.y,1-uv.y));
                float room = 1-smoothstep(.55,.59,uv.y)*(1-smoothstep(.85,.95,abs(uv.x*2-1)));
                light = lerp(light * room, float3(.87,.96,1)*(.45*Streak(x,99)+.25*side), seal);
                light += float3(1,.85,.63)*.23*i.uv.w*room;
                // 撕口与飞出的封条共用同一条曲线，避免露缝或重复覆盖。
                if (_Phase.y > 0)
                {
                    float edge = uv.y - (.115+(.5-uv.x)*.022+.014*abs(frac(uv.x*27+.1)-.5)+sin(uv.x*42)*.002);
                    clip(lerp(edge,-edge,i.uv.z));
                    light += float3(1,.87,.54)*Streak(edge,3400)*_Phase.y;
                    paper.a *= lerp(1,_Phase.z,i.uv.z);
                }
                #ifndef UNITY_COLORSPACE_GAMMA
                light *= .62;
                #endif
                paper.rgb = 1-(1-paper.rgb)*exp2(-1.83*light);
                #ifdef UNITY_UI_CLIP_RECT
                paper.a *= UnityGet2DClipping(i.local,_ClipRect);
                #endif
                return paper*i.color;
            }
            ENDCG
        }
    }
}
