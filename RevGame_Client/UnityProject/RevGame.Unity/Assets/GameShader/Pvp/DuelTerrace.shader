Shader "RevGame/Pvp/Duel Terrace"
{
    Properties
    {
        // 舞台最底层的独立精灵，由 Image 绑定，整幅取样。
        [PerRendererData] _MainTex ("飞瀑广场", 2D) = "white" {}
        // 线性数据场。红为景深，绿为水面与晶体，蓝为窗灯，透明通道为树影。
        [NoScaleOffset] _Zones ("广场分区", 2D) = "black" {}
        // 环境秒、月蚀深度、两席确认命中后各自的地环亮度。
        [HideInInspector] _SunPhase ("环境和月蚀", Vector) = (1.85,0,0,0)
        // 以屏幕左上为原点。两席脚底横坐标和各自的接触影权重。
        [HideInInspector] _Feet ("脚下投影", Vector) = (660,1260,0,0)
        // 两次落点的横坐标、双人共同站立线、屏幕宽度（以高 1080 换算）。
        [HideInInspector] _Ground ("地环与站立线", Vector) = (1215,705,835,1920)
        // 两席旋踢的地面中心与强度。亮边随攻方朝向翻转。
        [HideInInspector] _KickLight ("旋踢反光", Vector) = (0,0,0,0)
        // 关闭动态背景时，冻结太阳与树影，取消瀑布亮丝及晶面扫光。
        [HideInInspector] _Wind ("流动细节", Float) = 1
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off ZWrite Off ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"

            // 原画使用颜色采样，分区禁用 sRGB 和透明预乘。
            sampler2D _MainTex, _Zones;
            // 原画实际尺寸，换算预演 5000 像素宽的细节层级。
            float4 _MainTex_TexelSize;
            // 以下向量只由本局的镜头材质实例更新。
            float4 _SunPhase, _Feet, _Ground, _KickLight;
            // 跟随玩家的背景开关与设备预算。
            half _Wind;

            // 画布第一层不接收交互，保留上级透明度。
            struct Varyings
            {
                // 预留舞台平移与镜头震动的裁剪坐标。
                float4 position : SV_POSITION;
                // 左上起算的原画坐标和屏幕坐标。
                float4 uv : TEXCOORD0;
                // 背景淡出使用的顶点透明度。
                half alpha : TEXCOORD1;
            };

            // 正交画布在顶点阶段计算屏幕位置，取景偏移不会带走脚底投影。
            Varyings Vert(appdata_full input)
            {
                Varyings o;
                o.position = UnityObjectToClipPos(input.vertex);
                float4 projected = ComputeScreenPos(o.position);
                o.uv.xy = float2(input.texcoord.x, 1 - input.texcoord.y);
                o.uv.zw = float2(projected.x, projected.w - projected.y) / projected.w;
                o.alpha = input.color.a;
                return o;
            }

            // 一维柔光，距离除以半亮宽度后传入。
            float Bell(float x)
            {
                return exp2(-x * x);
            }

            // 二维椭圆光斑，横纵分别除以其半亮宽度。
            float Glow(float2 p, float2 center, float2 radius)
            {
                float2 q = (p - center) / radius;
                return exp2(-dot(q, q));
            }

            // 光束从左上云隙出发，只改变亮度，不拉动塔尖、钟面和旗帜。
            float Sunshine(float2 p, float t)
            {
                float2 d = p - float2(817, 145);
                float k = d.x / max(14., d.y);
                float w = sin(t * .48) * .041;
                float broad = .48 * Bell((k - .64 + w) * 3.) + .72 * Bell((k + .22 - w) * 6.);
                float slim = .55 * Bell((k - .33 - w) * 17.) + .33 * Bell((k - 1.39 + w) * 9.) + .39 * Bell((k + .43 + w) * 23.);
                float hair = .36 * Bell((k - .985 - w) * 45.) + .25 * Bell((k - .391 - w) * 47.) + .29 * Bell((k + .135 - w) * 53.);
                return (broad + slim + hair) * smoothstep(0., 68., d.y) * (1. - smoothstep(210., 590., d.y));
            }

            // 两段水帘沿各自的原画斜率流动，水雾在谷底散开。桥洞和崖壁保持不动。
            half3 Cataracts(float2 p, float t, half mask, half night)
            {
                float riverX = p.x < 1290. ? 1179. : 1416.;
                float h = p.y - 352.;
                float u = p.x - riverX + h * (p.x < 1290. ? .066 : .108);
                float streak = sin(h * .135 + u * .21 - t * 6. + sin(.345 * u) * 1.65) + .45 * sin(h * .167 + u * .26 - t * 9.);
                float stria = .6 + .18 * sin(.8 * u + sin(.15 * u) * 4.) + .17 * sin(2.83 * u + sin(h * .03));
                float drift = sin(.014 * p.x + sin(h * .054) + t * .63);
                float mist = Glow(p, float2(riverX - 4., 481. + drift * 5.), float2(102, 31));
                half3 tint = lerp(half3(.53,.86,1.), half3(.12,.74,.87), night);
                return tint * ((.044 + .050 * stria + _Wind * .044 * streak) * mask * (1. - smoothstep(61.,121.,h))
                    + mist * (.083 + .028 * drift) * _Wind);
            }

            // 左右晶体错相扫光。只在真实晶面内叠加窄光，触边结界另由原画布绘制。
            half3 Crystal(float2 p, float t, half mask, half night)
            {
                bool left = p.x < 1250.;
                float2 q = p - float2(left ? 429. : 2067., 280.);
                float v = t * .98 + (left ? .4 : 2.8);
                float pulse = .5 + .5 * sin(v);
                float sweep = Bell((q.y + q.x * .6 + 88. * sin(v * .7)) / 9.);
                half3 c = half3(.09,.85,.93) * (.13 + pulse * .10) * Glow(q, 0., float2(64,86));
                c += half3(.45,1.,.94) * mask * (.056 + pulse * .067 + sweep * .22 * _Wind + Bell(q.y * .38) * .13);
                float2 d = abs(q - (left ? float2(-30.,-8.) : float2(24.,-19.))) / (16. + 15. * pulse);
                float blade = max(Bell(d.x * 28.) * Bell(d.y * 1.35), Bell(d.y * 28.) * Bell(d.x * 1.6));
                float star = blade + .7 * exp2(-dot(d,d) * 49.) + .25 * exp2(-dot(d,d) * 8.41);
                c += half3(.95,1.,.98) * star * (.12 + .58 * pow(saturate(pulse), 5.)) * _Wind;
                return c * lerp(1., .69, night);
            }

            // 夜色与日照分别计算。月蚀由角色和法术同帧提供，夜里的窗灯从蓝通道读取。
            half3 Skyline(float2 p, half3 raw, half luma, half3 map, half center, half city, float t, half night)
            {
                half z = map.r;
                half nearField = smoothstep(.43,.72,z);
                half sky = 1. - smoothstep(.035,.18,z);
                half wall = smoothstep(.64,.70,z) * (1. - smoothstep(.74,.83,z));
                half ridge = 1. - smoothstep(.22,.39,z);
                half sun = Glow(p, float2(817,141), float2(258,178));
                half hot = Glow(p, float2(817,141), float2(84,62));
                half border = smoothstep(460.,1010.,abs(p.x-1250.));
                half3 baseColor = lerp(luma.xxx, raw, 1.16-.40*center-.08*wall);
                half3 day = baseColor * half3(.97,.97,1.02);
                // 栏杆收入冷色，保留屋瓦和山脊的受光面，角色金发后面的明暗更整齐。
                day = lerp(day, half3(.41,.68,.87), .20*ridge*(1.-sky));
                day = lerp(day, half3(.33,.55,.71), .12*(1.-nearField)*smoothstep(220.,520.,p.y));
                day *= 1.-.31*center-.20*border-.088*nearField;
                day += half3(.09,.115,.155)*center*(1.-luma);
                day = lerp(day, day*half3(.81,.91,1.10)+half3(.008,.019,.05), wall*.79);
                day = lerp(day, day*half3(.79,.88,1.03)+half3(.022,.038,.068), border);
                half haze = Glow(p,float2(1220.,469.),float2(460.,56.))*(1.-nearField);
                day += haze * half3(.06,.105,.12);
                half shaft = Sunshine(p,t)*(1.-.81*nearField)*(1.-.62*center);
                half room = 1.-.86*smoothstep(.36,.95,luma);
                day += half3(1.,.686,.326)*(sun*.226*room+hot*.093+shaft*.24*max(.65,room));
                day += half3(.014,-.016,-.042)*sun + half3(.12,.076,.018)*city*smoothstep(.6,.99,luma);
                day -= half3(.040,.038,.029)*center;
                day += half3(.056,.021,-.014)*smoothstep(.54,1.,luma)*(1.-center);
                half3 shoulder = max(day-.837,0.);
                day = min(day,.837)+.18*shoulder/(.17+shoulder);

                half3 moon = lerp(half3(.029,.042,.119),half3(.186,.313,.500),luma);
                moon += half3(.025,.031,.058)*(1.-z)+half3(.035,.050,.10)*sky;
                moon += half3(.01,.077,.105)*haze+half3(.057,.067,.113)*sun;
                moon *= 1.-.44*center-.25*border-.098*nearField;
                moon += half3(.018,.028,.036)*wall+city*half3(.042,.054,.09)*smoothstep(.48,.96,luma);
                moon += half3(.19,.28,.48)*(raw-luma)*.54;
                moon += half3(.88,.59,.25)*map.b*(.72-.38*center);
                moon += sky*half3(.11,.16,.21)*Glow(p,float2(1461,167),float2(449,153));
                half3 c = lerp(day, moon, night);
                if (p.y < 562. && abs(p.x-1250.) < 480.)
                {
                    c += Cataracts(p,t,map.g,night);
                }
                if (p.y < 562. && abs(p.x-1250.) > 530.)
                {
                    c += Crystal(p,t,map.g,night);
                }
                return c;
            }

            // 树影单独移动，地砖和铜罗盘保持原位。第二拍的青光只映在本次地环下方。
            half3 Stones(float2 uv, float2 p, float2 px, half3 raw, half luma, float t, half night)
            {
                float2 wind = float2(9.*sin(t*.72+p.y*.021)+5.*cos(p.x*.028-t*.5),6.*cos(t*.83+p.x*.023));
                half tree = tex2Dlod(_Zones,float4(uv+float2(wind.x,-wind.y)/float2(2500.,1000.),0.,0.)).a;
                half sunPatch = Glow(p,float2(1020.+.62*(p.y-806.),796.),float2(624.,165.));
                half softEdge = smoothstep(308.,1030.,abs(p.x-1250.));
                half cloud = sin(p.x*.0104-p.y*.024+t*.37+sin(p.x*.015+t*.26));
                half lightMask = saturate(.20+sunPatch*.776-.29*softEdge+.125*cloud-.53*tree*softEdge);
                half3 stone = lerp(luma.xxx,raw,.86);
                half3 cool = stone*half3(.53,.585,.737)+half3(.004,.019,.065);
                half3 warm = stone*half3(1.033,.947,.836)+half3(.052,.013,.004);
                half3 tile = lerp(cool,warm,lightMask);
                tile *= 1.-.31*smoothstep(844.,991.,p.y);
                half3 darkTile = (half3(.05,.073,.145)+luma*half3(.116,.19,.27))*(.77+.15*sunPatch);
                float2 dx = (px.x-_Ground.xy)/268.;
                float2 echo = exp2(-dx*dx)*_SunPhase.zw;
                darkTile += half3(0.,.086,.087)*max(echo.x,echo.y)*Bell((px.y-_Ground.z-6.)/63.);
                half3 floorColor = lerp(tile,darkTile,night);
                float2 r = (p-float2(1251.,829.))/float2(557.-.295*(829.-p.y),91.);
                float u = length(r);
                half rim = Bell((u-1.002)*92.)+.55*Bell((u-.894)*132.);
                half glint = Bell((r.x-.56*sin(t*.61)-.14*r.y)*5.)+.2*Bell((r.x+.87)*13.);
                floorColor += rim*(.22+.49*glint)*lerp(half3(.72,.49,.21),half3(.14,.37,.49),night);
                return floorColor + half3(.075,.033,-.004)*sunPatch*luma*luma*(1.-night);
            }

            // 背景始终用整图 UV。仅接触影与落击反光用镜头最后提交的屏幕坐标。
            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = float2(input.uv.x, 1.-input.uv.y);
                float2 p = input.uv.xy * float2(2500.,1000.);
                float2 px = input.uv.zw * float2(_Ground.w,1080.);
                half3 map = tex2D(_Zones,uv).rgb;
                half center = Glow(p,float2(1250,582),float2(595,221));
                half city = Glow(p,float2(1300.,228.),float2(230.,176.));
                half tile = smoothstep(.87,.99,map.r);
                float lod = 1.+1.12*(1.-smoothstep(.43,.72,map.r))+.58*center+.34*_SunPhase.y-city*.57;
                lod = max(0., lerp(lod,1.15,max(map.g,tile)) + log2(_MainTex_TexelSize.z / 5000.));
                half3 raw = tex2Dlod(_MainTex,float4(uv,0.,lod)).rgb;
                // 预演在显示色域调色。线性项目在入口转入同一色域，输出前再还原，角色与界面保持原色。
                #ifndef UNITY_COLORSPACE_GAMMA
                raw = LinearToGammaSpace(raw);
                #endif
                half luma = dot(raw,half3(.243,.676,.081));
                half3 c = 0.;
                UNITY_BRANCH
                if (tile < 1.)
                {
                    c = Skyline(p, raw, luma, map, center, city, _SunPhase.x, _SunPhase.y);
                }
                UNITY_BRANCH
                if (tile > 0.)
                {
                    c = lerp(c,Stones(uv,p,px,raw,luma,_SunPhase.x,_SunPhase.y),tile);
                }
                c *= 1.-.15*smoothstep(.6,1.07,length((input.uv.zw-.5)*float2(1.6,1.5)));
                // 互击时取较强一侧，投影和反光均不重复叠亮。
                float dy = px.y-_Ground.z;
                float2 dx = px.x-_Feet.xy;
                float2 shadow = (.58*exp2(-dx*dx/(78.*78.))*Bell((dy-1.)/7.5)
                    +.42*exp2(-dx*dx/(132.*132.))*Bell((dy-1.)/17.))*_Feet.zw;
                if (any(abs(_KickLight.zw) > 0.))
                {
                    float2 fade = abs(_KickLight.zw);
                    float2 off = px.x-_KickLight.xy;
                    float2 cut = off+sign(_KickLight.zw)*68.;
                    float2 shine = off-sign(_KickLight.zw)*140.;
                    float2 shade = fade*exp2(-cut*cut/(421.*421.));
                    float2 spec = fade*exp2(-shine*shine/(113.*113.));
                    c *= 1.-.29*max(shade.x,shade.y)*Bell((dy-39.)/137.);
                    c += half3(.97,.47,.132)*.24*max(spec.x,spec.y)*Bell((dy+6.)/15.);
                }
                c *= 1.-half3(.62,.66,.59)*max(shadow.x,shadow.y);
                c = saturate(c);
                #ifndef UNITY_COLORSPACE_GAMMA
                c = GammaToLinearSpace(c);
                #endif
                return half4(c,input.alpha);
            }
            ENDCG
        }
    }
}
