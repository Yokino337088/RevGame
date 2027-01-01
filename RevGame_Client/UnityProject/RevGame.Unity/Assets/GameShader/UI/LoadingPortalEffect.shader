// 雨后晴川 V3。沿用原加载材质与着色器 GUID，所有坐标按左上原点的 1920×1080 稿计算。
Shader "RevGame/UI/LoadingPortal"
{
    Properties
    {
        // RawImage 按等比裁切传入原画和采样坐标。此贴图不进入 Sprite Atlas。
        [PerRendererData] _MainTex ("加载底图", 2D) = "white" {}
        // 共享材质保持白色，面板透明度来自 uGUI 顶点色。
        _Color ("整体颜色", Color) = (1,1,1,1)
        _Mist ("山腰薄雾", 2D) = "black" {}
        _River ("河谷倒影", 2D) = "black" {}
        _Shore ("岩岸", 2D) = "black" {}
        _Birch ("桦叶与野草", 2D) = "black" {}
        _Flowers ("柳兰与蕨叶", 2D) = "black" {}
        _Light ("光束虹带水域", 2D) = "black" {}
        _Wind ("风场与波峰", 2D) = "black" {}
        _Effects ("阳光、水波、风、彩虹", Vector) = (1,1,1,1)
        _Motion ("动态背景", Float) = 1
        _Phase ("循环相位", Float) = 0
        // UGUI 蒙版和剪裁沿用默认属性名，动画不改变点击与 UI 层级。
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Use Alpha Clip", Float) = 0
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "PreviewType"="Plane" "CanUseSpriteAtlas"="False" }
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
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            sampler2D _MainTex, _Mist, _River, _Shore, _Birch, _Flowers, _Light, _Wind;
            half4 _Color;
            float4 _Effects;
            float _Phase, _Motion;
            float4 _ClipRect;

            // RawImage 传入已裁切的图片 UV 与继承的透明度。
            struct PortalVertex
            {
                float4 position : POSITION;
                float2 artUv : TEXCOORD0;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            // 视口坐标独立保护文字区域。
            struct PortalVaryings
            {
                float4 position : SV_POSITION;
                float2 artUv : TEXCOORD0;
                float4 screen : TEXCOORD1;
                float2 localPosition : TEXCOORD2;
                half4 color : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            // 保持原画构图的图片 UV 与视口 UV 分离，超宽裁剪时树梢仍贴着枝干。
            PortalVaryings Vert(PortalVertex vertex)
            {
                PortalVaryings output;
                UNITY_SETUP_INSTANCE_ID(vertex);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.position = UnityObjectToClipPos(vertex.position);
                output.artUv = vertex.artUv;
                output.screen = ComputeScreenPos(output.position);
                output.localPosition = vertex.position.xy;
                output.color = vertex.color * _Color;
                return output;
            }

            // 原稿在 sRGB 数值域预乘。图层以数据纹理导入，固定采样原级，避免分支内取隐式导数。
            float4 Layer(sampler2D source, float2 uv)
            {
                // 数据纹理已在烘焙时预乘，必须在双线性插值前完成，避免雾边和叶缘发黑。
                return tex2Dlod(source, float4(uv.x, 1.0 - uv.y, 0., 0.));
            }

            static const float2 px = float2(1.0/1920.0,1.0/1080.0);
            static const float rev = 0.15915494309;
            static const float2 sun = float2(478.0,345.0);
            static const float2 bow = float2(1070.0,936.0);

            // 保持半透明花瓣、叶缘和雾边本色。
            float3 Composite(float3 under, float4 top)
            {
                return under*(1.0-top.a)+top.rgb;
            }


            // 旋转采样方向，画面其余部分不跟随。
            float2 spin(float2 v, float r)
            {
                float2 z = float2(cos(r),sin(r));
                return float2(dot(v,z),dot(v,float2(-z.y,z.x)));
            }

            // 大扇区每轮顺时针走 36 度，细束在云隙中小幅往复。
            float3 morning(float3 sky, float2 p, float t, float weight, out float valley)
            {
                valley=0.0;
                float2 d=p-sun;
                float r=length(d);
                if (weight<0.001 || r>778.0 || r<62.0)
                {
                    return sky;
                }
                float daylight=smoothstep(70.0,85.0,r)*(1.0-smoothstep(568.0,772.0,r));
                float2 fan=spin(d,t*0.1+0.045)*0.325;
                float first=Layer(_Light,(float2(266.,266.)+fan)*px).a;
                float second=Layer(_Light,(float2(266.,266.)+spin(d,0.253+0.044*sin(t))*0.32)*px).a;
                float pulse=0.86+0.14*sin(t*2.0-0.4+d.x*0.007);
                float shafts=(first*0.48 + second*0.18)*pulse*daylight;
                float aura=0.0;
                if (r<198.0)
                {
                    aura=Layer(_Light,(float2(739.,260.)+spin(d,t/3.0)*0.98)*px).a;
                    aura*=(1.0-smoothstep(173.,197.,r))*(0.8+0.2*cos(t*2.0));
                }
                float light=weight*(shafts+0.42*aura);
                // 让亮部偏向象牙白，保留蓝天和云脚的色相。
                float3 warmed=lerp(sky,float3(1.,0.997,0.841),light);
                warmed+=weight*shafts*float3(.062,.039,.018);
                valley=shafts*weight*(1.0-smoothstep(270.,550.,r));
                return warmed;
            }

            // 沿水汽形成的真实虹带滑过。微小径向偏移带出内外圈密度差。
            float3 spectrum(float3 sky,float2 p,float t,float weight)
            {
                float2 d=p-bow;
                float r=length(d);
                float along=atan2(d.x,-d.y);
                float roll=cos(t-6.55*along+1.8);
                float crest=smoothstep(-.29,.99,roll);
                float drift=weight*(4.6*sin(t-3.8*along)+1.12*sin(2.*t+5.1*along));
                float2 sampleAt=p-d/max(1.,r)*drift;
                float4 prism=Layer(_Light,sampleAt*px);
                // 约束流光与色散在弧内，不跨过雪山山脊。
                float spread=smoothstep(.08,.49,prism.a);
                float level=1.+weight*(-.20+.25*sin(2.*t-3.8*along)+.70*crest);
                float lum=dot(prism.rgb,float3(.25,.6,.15));
                float3 chroma=prism.rgb+weight*(prism.rgb-lum.xxx)*(.17+.15*crest);
                float3 tinted=sky*(1.-prism.a*level)+level*chroma;
                float edge=1.0-smoothstep(1.6,7.8,abs(r-826.-drift));
                float pearl=weight*spread*crest*(.065+.2*edge);
                return lerp(tinted,float3(1.,1.,.89),pearl);
            }

            // 同一阵风沿河岸从左向右走。叶梢、燕麦、柳兰、蕨叶的相位稍有滞后。
            float gust(float2 p,float t,float delay)
            {
                float s=t-delay;
                float x=p.x+0.36*p.y;
                float wave=s*2.0-x*.0072;
                float packet=.55+.45*smoothstep(-.87,.7,sin(s-x*.0042+.08));
                return packet*(.18+.67*sin(wave)+.27*sin(4.*s-x*.0137+.9)
                                +.125*sin(6.*s-.036*p.x-.019*p.y));
            }

            // 由根部到花尖逐渐弯曲，第二分量表示受风时穗头轻微下垂。
            float2 bend(float g,float a)
            {
                return float2(a*g,abs(a)*(.118*g*g+.042*g));
            }

            // 湖面上的两次小涟漪，按岸边透视压扁，回到起点前完全消退。
            float ring(float2 d,float age,float size)
            {
                float2 q=d*float2(1.,5.55);
                float r=size*age*(2.-age);
                float dist=length(q)-r;
                float rim=1.-smoothstep(.5,5.1,abs(dist));
                rim+=.49*(1.-smoothstep(1.,5.75,abs(dist+18.)));
                float edge=.71+.29*sin(q.x*.076+q.y*.045);
                return rim*edge*smoothstep(.01,.14,age)*(1.-smoothstep(.22,.81,age));
            }

            // 遮罩中的两排笔触沿主流和回水移动，带边缘淡出，避免采样到旁边的图层。
            float brush(float2 flow,float row)
            {
                float2 f=frac(flow);
                float fade=smoothstep(0.,.045,f.y)*(1.0-smoothstep(.955,1.,f.y));
                return Layer(_Wind,float2(f.x,(row+(f.y-.5)*47.)*px.y)).a*fade;
            }

            // 日照形成断续的碎金。高亮只停留在若干个波峰上。
            float glitter(float2 p,float2 center,float phase,float k)
            {
                float2 d=(p-center-float2(19.*sin(phase),3.8*sin(phase-1.1)))/k;
                float glintLine=exp(-abs(d.x)*.059-abs(d.y)*.89);
                float crossRay=exp(-abs(d.x)*.87-abs(d.y)*.22);
                float halo=exp(-dot(d,d)*.005);
                return (glintLine+.75*crossRay+.21*halo)*smoothstep(-.39,.99,cos(phase));
            }

            // 水平方向有细小的来流，主波由远向近展开。透视使远处的波长、波幅变小。
            float3 river(float3 underlay,float2 p,float t,float weight,float light)
            {
                float mask = 0.0;
                if (p.y >= 533.0 && p.y <= 973.0)
                {
                    mask = Layer(_Light,p*px).a * weight;
                }
                float3 rgb;
                if (mask < .0001)
                {
                    rgb = Composite(underlay,Layer(_River,p*px));
                }
                else
                {
                    float depth=smoothstep(600.,839.,p.y);
                    float lake=mask*smoothstep(608.,653.,p.y);
                    float creek=mask*(1.-smoothstep(597.,614.,p.y));
                    float loop=t*rev;
                    float x=p.x;
                    float y=p.y-610.;
                    // 空间坐标先弯曲再传播，避开等距直线和整张倒影一起抖动。
                    float path=y*(.218-.000295*y)+.78*sin(x*.013-t)+.61*sin(x*.004+1.7);
                    float broad=sin(path-4.*t);
                    float ripple=sin(.403*y-6.*t+1.39*sin(x*.021-2.*t)+broad*.63);
                    float crossWave=sin(.141*y+x*.011-3.*t+.72*sin(path*.7));
                    float2 warp=float2(5.4*broad+1.41*ripple+2.2*crossWave,
                                   .61*ripple+1.93*crossWave+1.34*broad)*(.52+.55*depth);
                    float2 fine=float2(3.2*sin(t*3.+p.y*.53),.41*cos(t*2.+x*.04));
                    float2 uv=(p+warp*lake+fine*creek)*px;
                    rgb=Composite(underlay,Layer(_River,uv));
                    if (creek > 0.)
                    {
                        float thread=smoothstep(.48,1.,sin(x*.035+y*.18-t*3.));
                        rgb=lerp(rgb,float3(1.,1.,.9),creek*thread*.69);
                    }
                    if (lake >= .001)
                    {
                        float tilt=.037*sin(x*.013-t)+.022*sin(.024*x+.15*y-3.*t);
                        float field=y*(.024-.000031*y)+tilt;
                        float crest=brush(float2((x+29.*broad)/1919.,field-loop*2.),453.);
                        float reflected=brush(float2((x+34.*crossWave)/1919.,field*1.61-loop*3.),505.);
                        float high=smoothstep(.21,.98,broad);
                        float low=smoothstep(.2,1.,-crossWave);
                        float bands=(.047+.073*high)*(.76+.24*sin(x*.041+4.*t));
                        rgb=lerp(rgb,float3(.021,.322,.36),low*lake*.136);
                        rgb=lerp(rgb,float3(.84,1.,.88),lake*(bands+.49*crest+.31*reflected));
                        float trail=max(0.,1.-length((p-float2(543.+26.*sin(t),741.))/float2(280.,190.)));
                        float spark=glitter(p,float2(532.,677.),3.*t+.3,.96)
                                   +glitter(p,float2(676.,713.),4.*t+3.6,1.)
                                   +glitter(p,float2(429.,744.),3.*t+1.9,1.23)
                                   +glitter(p,float2(565.,760.),4.*t+.8,1.42)
                                   +glitter(p,float2(504.,805.),3.*t+4.8,1.46)
                                   +glitter(p,float2(912.,705.),2.*t+5.5,.94)
                                   +glitter(p,float2(1276.,785.),2.*t+1.5,.71);
                        spark+=trail*((.17+.49*high)*crest+.24*reflected+.24*smoothstep(.82,.992,ripple));
                        rgb=lerp(rgb,float3(1.,.993,.8),min(1.,spark*lake*(.71+.43*light)));
                        float circles=ring(p-float2(1343.,775.),frac(loop+.09),114.)
                                     +ring(p-float2(784.,814.),frac(loop+.62),92.);
                        rgb=lerp(rgb,float3(.87,1.,.92),.72*lake*circles);
                    }
                }
                return rgb;
            }

            // 按原画的遮挡次序合成，先在设计稿色彩空间处理，再转换到项目工作空间。
            float4 Frag(PortalVaryings input) : SV_Target
            {
                float2 vUV = float2(input.artUv.x, 1.0 - input.artUv.y);
                float2 p=vUV/px;
                float4 fx=_Motion * _Effects;
                float t=_Phase;
                float glade=0.;
                float3 c=Layer(_MainTex,float2(p.x,min(573.0,p.y))*px).rgb;
                if (p.y<577.0)
                {
                    c=morning(c,p,t,fx.x,glade);
                    if (p.x>951. && p.y<491.)
                    {
                        c=spectrum(c,p,t,fx.w);
                    }
                }
                if (p.y>165. && p.y<636.)
                {
                    float4 hill=Layer(_MainTex,(p+float2(0.,425.))*px);
                    c=Composite(c,hill);
                    c=lerp(c,float3(1.,.932,.682),glade*hill.a*.54);
                }
                if (p.y>304. && p.y<490.)
                {
                    float mist=16.*sin(t+p.y*.006)+4.*sin(2.*t+p.x*.002);
                    float2 roll=float2(mist,.97*sin(t+p.x*.004))*fx.z;
                    c=Composite(c,Layer(_Mist,(p-roll)*px));
                }
                c=river(c,p,t,fx.y,fx.x);
                c=Composite(c,Layer(_Shore,vUV));
                if (p.y>518. && p.y<742. && fx.x+fx.z>0.)
                {
                    float2 slopeAt=p*float2(.439,.8)+float2(761.,-283.);
                    float slope=Layer(_Wind,slopeAt*px).a;
                    float moving=smoothstep(.21,1.,sin(t*3.0-p.x*.022+p.y*.087+.6*sin(t-p.x*.038)));
                    float meadow=0.;
                    if (p.x<847.)
                    {
                        // 让与天空同角度的光束掠过左岸。只照亮坡面，树干与近岸石块保持原色。
                        float2 fromSun=spin(p-sun,.1*t+.045)*.393;
                        meadow=Layer(_Light,(float2(266.,266.)+fromSun)*px).a;
                    }
                    c=lerp(c,float3(1.,.943,.57),slope*(moving*.22*fx.z+meadow*.26*fx.x));
                }
                if (p.y<428. && (p.x<740. || p.x>1627.))
                {
                    // 画幅最外侧不做越界采样，保留叶片切入画面的自然轮廓。
                    float inside=smoothstep(0.,38.,min(p.x,1920.-p.x))*smoothstep(0.,22.,p.y);
                    float tip=Layer(_Wind,vUV).a*fx.z*inside;
                    float air=gust(p,t,-.24);
                    float2 push=float2(10.6*air,4.7*air+1.69*sin(3.*t+p.x*.021))*tip;
                    float4 leaf=Layer(_Birch,(p-push)*px);
                    float rim=pow(max(0.,sin(t*3.-p.x*.019+p.y*.028)),3.0);
                    leaf.rgb+=tip*leaf.a*rim*float3(.085,.062,.006);
                    c=Composite(c,leaf);
                }
                if (p.y>532. && (p.x<683. || p.x>1234.))
                {
                    float dist=min(p.x,1920.-p.x);
                    float safeWind=fx.z*smoothstep(0.,60.,dist);
                    float q=Layer(_Wind,vUV).a*safeWind;
                    float h=p.y-.36*dist;
                    float air=gust(p,t,0.);
                    float2 oats=bend(air,17.4*q*(1.-smoothstep(610.,818.,h)));
                    c=Composite(c,Layer(_Birch,(p-oats)*px));
                    float stalk=gust(p+float2(14.,0.),t,.19);
                    float force=(1.-smoothstep(642.,891.,h))*q;
                    float2 petal=bend(stalk,13.3*force);
                    c=Composite(c,Layer(_Flowers,(p-petal)*px));
                    if (p.y>707.)
                    {
                        float fernGust=gust(p,t,.46);
                        float root=1.-smoothstep(752.+dist*.25,1044.,p.y);
                        float2 fern=bend(fernGust,8.4*safeWind*root*(.39+.61*q));
                        c=Composite(c,Layer(_Flowers,(p-float2(0.,600.)-fern)*px));
                    }
                }
                // 按屏幕坐标给下方文字压暗，宽屏裁切不能带走这层衬色。
                float2 screen = input.screen.xy / input.screen.w;
                float2 design = float2(screen.x,1.-screen.y)*float2(1920.,1080.);
                float shade = saturate((design.y-797.)/283.);
                float dim = .10*saturate(shade/.25)+.34*saturate((shade-.25)/.42)+.27*saturate((shade-.67)/.33);
                c=lerp(c,float3(.032,.18,.23),dim);
                float r = length((design-float2(960.,982.))/float2(641.,153.));
                c=lerp(c,float3(.057,.227,.244),.89*(.99-.21*saturate(r/.57)-.78*saturate((r-.57)/.43)));
                #ifndef UNITY_COLORSPACE_GAMMA
                    c=GammaToLinearSpace(saturate(c));
                #endif
                float4 color=float4(c,1.)*input.color;
                #ifdef UNITY_UI_CLIP_RECT
                    color.a*=UnityGet2DClipping(input.localPosition,_ClipRect);
                #endif
                #ifdef UNITY_UI_ALPHACLIP
                    clip(color.a-.001);
                #endif
                return color;
            }
            ENDCG
        }
    }
    FallBack Off
}
