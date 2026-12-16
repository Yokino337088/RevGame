// 小屋原画的局部魔法动效：RGB遮罩分别限定天空/水面/晶石药瓶发光，屋体与人物站台保持稳定。
Shader "RevGame/Background/LobbyMagicCottage"
{
    Properties
    {
        _ChapterTex ("大厅小屋原画", 2D) = "white" {}
        _RegionMask ("R天空G水面B发光遮罩", 2D) = "black" {}
        _NatureMask ("R草木G小屋B烟囱遮罩", 2D) = "black" {}
        _WaterAmount ("水面折射幅度", Range(0,.015)) = .006
        _WaterSpeed ("水波速度", Range(0,3)) = .8
        _WaterLight ("水波亮纹强度", Range(0,1)) = .32
        _WindAmount ("草木摆动幅度", Range(0,.012)) = .0045
        _WindSpeed ("风速", Range(0,3)) = 1.2
        _MagicGlow ("魔法晶石柔光", Range(0,1)) = .55
        _CottageMagic ("小屋魔法扫光与光点", Range(0,1)) = .38
        _SmokeAmount ("烟囱烟雾摆动", Range(0,.01)) = .003
        _SkyGlow ("天空日照变化", Range(0,.15)) = .025
        [HideInInspector] _StaticBackdrop ("静态背景", Float) = 0
        _EffectTime ("时钟 -1跟随Unity", Float) = -1
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Opaque" }
        Cull Off
        ZWrite Off
        ZTest Always
        Blend Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            sampler2D _ChapterTex, _RegionMask, _NatureMask;
            // xy 是原画每个像素的 UV 尺寸，zw 是保留原始分辨率的宽高。
            float4 _ChapterTex_TexelSize;
            float _WaterAmount, _WaterSpeed, _WaterLight, _WindAmount, _WindSpeed;
            float _MagicGlow, _CottageMagic, _SmokeAmount, _SkyGlow, _EffectTime, _StaticBackdrop;
            struct app { float4 vertex:POSITION; float2 uv:TEXCOORD0; };
            struct v2f { float4 vertex:SV_POSITION; float2 uv:TEXCOORD0; };
            v2f vert(app v)
            {
                v2f o;
                o.vertex=UnityObjectToClipPos(v.vertex);
                o.uv=v.uv;
                return o;
            }

            // 按相邻中心像素的颜色范围限制三次插值，保住墨线轮廓并避免高反差边缘出现亮边。
            float3 CottageCubic(float3 p0, float3 p1, float3 p2, float3 p3, float t)
            {
                float3 value = p1 + 0.5 * t * (p2 - p0 + t *
                    (2.0 * p0 - 5.0 * p1 + 4.0 * p2 - p3 + t * (3.0 * (p1 - p2) + p3 - p0)));
                return clamp(value, min(p1, p2), max(p1, p2));
            }

            // 在已居中的原画 texel 上取横向四点。纹理的 Clamp 设置负责裁切出界邻点。
            float3 CottageRow(float2 center, float2 stepX, float blend)
            {
                float3 left = tex2Dlod(_ChapterTex, float4(center - stepX, 0, 0)).rgb;
                float3 first = tex2Dlod(_ChapterTex, float4(center, 0, 0)).rgb;
                float3 second = tex2Dlod(_ChapterTex, float4(center + stepX, 0, 0)).rgb;
                float3 right = tex2Dlod(_ChapterTex, float4(center + 2.0 * stepX, 0, 0)).rgb;
                return CottageCubic(left, first, second, right, blend);
            }

            // 大屏放大时按两个方向重建原画。缩小画面使用原有过滤，从未变形的 UV 导数判断屏幕采样比例。
            float3 SampleCottage(float2 uv, float2 dx, float2 dy)
            {
                float2 size = _ChapterTex_TexelSize.zw;
                float footprint = max(length(dx * size), length(dy * size));
                UNITY_BRANCH if (footprint >= 1.0)
                {
                    return tex2Dgrad(_ChapterTex, uv, dx, dy).rgb;
                }

                float2 texel = _ChapterTex_TexelSize.xy;
                float2 local = uv * size - 0.5;
                float2 center = (floor(local) + 0.5) * texel;
                float2 blend = frac(local);
                float2 stepX = float2(texel.x, 0);
                float2 stepY = float2(0, texel.y);
                return CottageCubic(CottageRow(center - stepY, stepX, blend.x),
                    CottageRow(center, stepX, blend.x), CottageRow(center + stepY, stepX, blend.x),
                    CottageRow(center + 2.0 * stepY, stepX, blend.x), blend.y);
            }

            // 先按罩图计算水面、草木与烟雾位移，再按实际画幅还原原画颜色，最后叠上原有局部发光。
            float4 frag(v2f i):SV_Target
            {
                // 静态时保留大屏原画重建，跳过风、雾、水纹和两张遮罩。
                UNITY_BRANCH if (_StaticBackdrop > .5)
                {
                    return float4(SampleCottage(i.uv, ddx(i.uv), ddy(i.uv)), 1);
                }
                float t=_EffectTime>=0?_EffectTime:_Time.y;
                float3 mask=tex2D(_RegionMask,i.uv).rgb;
                float3 nature=tex2D(_NatureMask,i.uv).rgb;
                // 两个方向的周期波叠加：频率/速度不同才能看见交叉波纹，而不是整池平移。
                // 使用现有G遮罩，睡莲与岸线不随水采样偏移；参数为UV幅度，0关闭该效果。
                float waterTime=t*_WaterSpeed;
                float wave1=i.uv.x*85+i.uv.y*57-waterTime*2.1;
                float wave2=i.uv.x*-41+i.uv.y*103+waterTime*1.6;
                float2 wave=float2(cos(wave1)*.7+cos(wave2)*.3,sin(wave1)*.25+sin(wave2)*.4);
                float2 uv=i.uv;
                uv+=wave*_WaterAmount*mask.g;
                // 植物风动只偏移绿色区域，低频阵风+高频叶片细摆；空间相位使不同草丛不同时摇摆。
                float wind=t*_WindSpeed;
                float gust=sin(i.uv.x*19+i.uv.y*7-wind)*.65+sin(i.uv.y*71+wind*2.2)*.35;
                uv.x+=gust*_WindAmount*nature.r;
                uv.y+=sin(i.uv.x*33-wind*1.3)*_WindAmount*.18*nature.r;
                // 烟雾从烟囱向上漂，B遮罩限制屋顶保持稳定，不重绘整栋房子。
                uv.x+=sin(i.uv.y*49-t*.7)*_SmokeAmount*nature.b;
                float3 color=SampleCottage(saturate(uv),ddx(i.uv),ddy(i.uv));
                // 用波形导数形成窄亮纹，加扩散圆波，提升水塘辨识度；避免只有透明UV偏移看不出动效。
                float ridge=pow(saturate(.5+.5*sin(wave1+sin(wave2)*.55)),12);
                float2 pond=(i.uv-float2(.80,.095))*float2(1.78,1);
                float rings=pow(saturate(.5+.5*cos(length(pond)*175-waterTime*2.4)),18);
                color+=fixed3(.45,.78,.92)*(ridge*.75+rings*.45)*mask.g*_WaterLight;
                color*=1+gust*nature.r*.025;
                // 原画晶石的轮廓保留，颜色沿遮罩呼吸；窗边周期扫光与稀疏光点构成魔法小屋氛围。
                color+=fixed3(.25,.9,.48)*mask.b*(.58+.42*sin(t*1.4))*_MagicGlow;
                float scan=pow(saturate(.5+.5*sin(i.uv.x*11+i.uv.y*13-t*.6)),16);
                color+=fixed3(.25,.62,.37)*nature.g*scan*_CottageMagic*.42;
                float2 grid=i.uv*float2(38,22);
                float2 cell=floor(grid);
                float seed=frac(sin(dot(cell,float2(127.1,311.7)))*43758.5453);
                float2 local=frac(grid)-float2(.5+sin(t*.35+seed*6)*.16,.5+cos(t*.4+seed*5)*.19);
                float spark=(1-smoothstep(.012,.075,length(local)))*step(.78,seed);
                spark*=pow(saturate(.5+.5*sin(t*1.3+seed*17)),3);
                color+=fixed3(.68,1,.58)*spark*nature.g*_CottageMagic;
                color+=fixed3(1,.88,.6)*mask.r*_SkyGlow*(.5+.5*sin(uv.x*7+t*.18));
                return float4(saturate(color),1);
            }
            ENDCG
        }
    }
}
