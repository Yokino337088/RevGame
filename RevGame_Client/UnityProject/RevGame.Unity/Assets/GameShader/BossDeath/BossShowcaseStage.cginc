// 章节编号为编译期常量，入场、退场各有独立的取样轨迹、材质变化和节拍。输出使用预乘 Alpha。
#include "BossShowcaseInk.cginc"
#include "BossCinematicFields.cginc"
float _Arrival, _ShellScale, _BattleSurge;
float4 _Montage;
sampler2D _StageScenery;
float4 _SceneryRect;
float4 _BattleOrigin;
#if SHOWCASE_CHAPTER == 6
// 沿用第六章材质上的灯宽、范围与强度，控制神殿后方天光，主将脸上由原画表面接光。
float _BeamWidth, _BeamGlowWidth, _BeamBrightness, _BeamLength, _AuraScale;
#endif

// 反查的是原角色帧，域外必须透明。被位移的像素携带自己的 RGB、轮廓与法线一起走。
half4 PortraitSource(v2f i, float2 q)
{
    half4 c = SampleSpriteTexture(_FrameUV.xy + clamp(q, .001, .999) * _FrameUV.zw) * i.color;
    c.a *= step(max(abs(q.x-.5), abs(q.y-.5)), .5);
    return c;
}

half3 KeyColor()
{
#if SHOWCASE_CHAPTER == 1
    return half3(.66,.78,1);
#elif SHOWCASE_CHAPTER == 2
    return half3(1,.65,.22);
#elif SHOWCASE_CHAPTER == 3
    return half3(.23,.90,1);
#elif SHOWCASE_CHAPTER == 4
    return half3(.49,.95,.36);
#elif SHOWCASE_CHAPTER == 5
    return half3(.52,.84,1);
#else
    return half3(1,.83,.41);
#endif
}

float2 WeaponPivot()
{
#if SHOWCASE_CHAPTER == 1
    return float2(.15,.68);
#elif SHOWCASE_CHAPTER == 2
    return float2(.18,.57);
#elif SHOWCASE_CHAPTER == 3
    return float2(.19,.77);
#elif SHOWCASE_CHAPTER == 4
    return float2(.47,.33);
#elif SHOWCASE_CHAPTER == 5
    return float2(.27,.46);
#else
    return float2(.20,.81);
#endif
}

// 逆向取样只用于还原原画坐标。这里的 t 始终正向走，武器先发力，再带动角色落位。
float2 ArrivalCoordinates(float2 uv, float t)
{
    float left = 1 - smoothstep(.02,.77,t);
#if SHOWCASE_CHAPTER == 1
    return uv - float2(-.20,.15)*left - float2(.065,-.024)*sin(3.14159*t)*left*(uv.y-.24);
#elif SHOWCASE_CHAPTER == 2
    float draw = sin(3.14159*saturate(t/.52)) * .12;
    float recoil = sin(3.14159*saturate((t-.46)/.25)) * .046;
    return uv + float2(.15*left + draw*(1-saturate(abs(uv.y-.5)*2)) - recoil, .035*left);
#elif SHOWCASE_CHAPTER == 3
    float2 p = uv-WeaponPivot();
    return WeaponPivot()+DeathRotate(p, left*(.19-length(p)*.28)) + float2(sin(uv.y*18-t*9)*.026,.10)*left;
#elif SHOWCASE_CHAPTER == 4
    float sweep = smoothstep(.19,.43,t) - smoothstep(.44,.65,t);
    return uv + float2((.24-.36*smoothstep(.25,.70,uv.y))*left + .10*sweep*(uv.y-.46), .052*left);
#elif SHOWCASE_CHAPTER == 5
    float strike = sin(3.14159*saturate((t-.47)/.23));
    return float2((uv.x-.5)/(1+.058*strike)+.5, (uv.y-.12)/(1-.09*strike)+.12+.20*left);
#else
    float2 pivot = WeaponPivot();
    float2 p = uv-pivot;
    return pivot + float2(p.x/(1-left*.26)-left*.12*p.y,p.y+left*.08);
#endif
}

// 退场有物质运动。断刃横错、羽片落下、水体回卷、泥面下沉、盾片坠落、叶片上浮。
float2 ExitCoordinates(float2 uv, float t)
{
    float drift = smoothstep(.14,1,t);
    float2 p=uv-.5;
#if SHOWCASE_CHAPTER == 1
    float band = floor((p.x*.62+p.y)*12);
    return uv - float2(.28,.17)*(frac(band*.618+.34)-.23)*drift;
#elif SHOWCASE_CHAPTER == 2
    float feather = floor((p.x*.48+p.y)*9);
    return uv + float2((frac(feather*.618)-.44)*.28, .12+frac(feather*.414)*.27)*drift;
#elif SHOWCASE_CHAPTER == 3
    float2 drain = float2(.51,.36);
    p = (uv-drain)/lerp(1,.24,drift);
    return drain + DeathRotate(p, drift*(2.6-saturate(length(p))*1.8));
#elif SHOWCASE_CHAPTER == 4
    return uv + float2(sin(uv.y*19+t*7)*.027*drift,drift*.40);
#elif SHOWCASE_CHAPTER == 5
    float2 tile=floor(float2(uv.x*6.8+uv.y*1.9,uv.y*5));
    float seed=DeathHash(tile);
    return uv+float2((seed-.46)*.24, (.07+.48*seed)*drift)*drift;
#else
    float leaf=floor((uv.x+uv.y*.33)*11);
    return uv-float2(sin(leaf*2.4+drift*2)*.15,.10+.31*frac(leaf*.618))*drift;
#endif
}

float ArrivalOrder(float2 uv, half4 surface)
{
    float2 p=uv-WeaponPivot();
#if SHOWCASE_CHAPTER == 1
    float order=.36 + p.x*.66 - p.y*.40;
#elif SHOWCASE_CHAPTER == 2
    float order=.13+abs(p.y)*.42+p.x*.88;
#elif SHOWCASE_CHAPTER == 3
    float order=length(p*float2(.85,1.12))*.89 + sin(p.y*17+p.x*8)*.044;
#elif SHOWCASE_CHAPTER == 4
    float order=.11+abs(p.y)*1.2+abs(p.x)*.38+sin(p.x*8)*.09;
#elif SHOWCASE_CHAPTER == 5
    float order=.18+uv.y*.66+.11*abs(frac(uv.x*3+uv.y*.6)-.5);
#else
    float order=.06+length(p*float2(1.05,.79))*.94;
#endif
    return saturate(order-surface.b*.19);
}

float ExitOrder(float2 uv, half4 s)
{
#if SHOWCASE_CHAPTER == 1
    return saturate(.20+uv.y*.30+(1-uv.x)*.18+DeathNoise(uv*18)*.36+s.b*.15);
#elif SHOWCASE_CHAPTER == 2
    return saturate(.12+uv.y*.54+frac(floor((uv.x*.5+uv.y)*11)*.618)*.28+s.b*.10);
#elif SHOWCASE_CHAPTER == 3
    return saturate(1-length((uv-float2(.51,.36))*float2(1,.90))*.96);
#elif SHOWCASE_CHAPTER == 4
    return saturate(.03+uv.y*.86+sin(uv.x*18)*.028+DeathNoise(uv*9)*.12);
#elif SHOWCASE_CHAPTER == 5
    float2 tile=floor(float2(uv.x*6.8+uv.y*1.9,uv.y*5));
    return saturate(.10+DeathHash(tile)*.51+uv.y*.27+s.b*.13);
#else
    return saturate(.20+uv.y*.28+(1-uv.x)*.12+s.b*.34+DeathNoise(uv*10)*.16);
#endif
}

half4 ArrivalBody(v2f i,float2 uv,float2 screen,float t)
{
    float2 q=ArrivalCoordinates(uv,t);
    half4 art=PortraitSource(i,q);
    half4 s=BossSurfaceData(q);
    float travel=lerp(-.18,1.15,smoothstep(.035,.75,t));
    float field=ArrivalOrder(q,s);
    half awake=smoothstep(field-.065,field+.065,travel);
    half edge=1-smoothstep(.012,.045+_RimWidth,abs(field-travel));
    half first=smoothstep(.035,.23,t);
    half silhouette=first*.73;
    half3 key=KeyColor();
    half3 lamp=normalize(float3(lerp(-.90,.67,t),.65-t*.36,.43));
    half3 original=RelightBoss(art.rgb,s,lamp,key,Envelope(t));
    half3 dark=art.rgb*.31+key*(.035+.12*s.b);
    half3 color=lerp(dark,original,awake)+key*edge*(.10+s.b*.63)*first*clamp(_Intensity,.6,1.7);
    color+=ElementOnBody(SHOWCASE_CHAPTER,q,s,t,key)*Envelope(t)*.63;
    half cover=StageWipe(SHOWCASE_CHAPTER,screen,_Montage);
    color=lerp(color,color*.36+key*(.09+s.b*.28),cover*.67);
    half a=art.a*lerp(silhouette,1,awake);
    return half4(color*a,a);
}

half4 ExitBody(v2f i,float2 uv,float2 screen,float t)
{
    float2 q=ExitCoordinates(uv,t);
    half4 art=PortraitSource(i,q);
    half4 s=BossSurfaceData(q);
    float order=ExitOrder(q,s);
    float destroy=lerp(-.16,1.19,smoothstep(.12,.98,t));
    half keep=smoothstep(destroy-.028,destroy+.042,order);
    half seam=(1-smoothstep(.018,.09,abs(order-destroy)))*Envelope(t);
    half3 key=KeyColor();
    half3 color=RelightBoss(art.rgb,s,normalize(float3(.75-t,.30,.45)),key,Envelope(t));
#if SHOWCASE_CHAPTER == 3
    color=lerp(color, key*(.25+.63*dot(art.rgb,half3(.29,.57,.14))), smoothstep(.22,.88,t)*.55);
#elif SHOWCASE_CHAPTER == 4
    half wet=saturate(1-abs(q.y-destroy)*3)*Envelope(t);
    color=lerp(color,color*half3(.43,.55,.31),wet*.67);
#elif SHOWCASE_CHAPTER == 5
    half frost=smoothstep(.02,.33,t)*(1-smoothstep(.68,.96,t));
    color=lerp(color,half3(.30,.53,.68)+art.rgb*.29,frost*(.23+s.b*.59));
#elif SHOWCASE_CHAPTER == 6
    color=lerp(color,color*.40,smoothstep(.16,.66,t)*(1-s.b));
#endif
    color+=lerp(key,_Secondary.rgb,.16)*seam*(.24+s.b*.55);
    color+=ElementOnBody(SHOWCASE_CHAPTER,q,s,t,key)*Envelope(t)*(.22+seam*.61);
    color=lerp(color,color*.43+key*(.08+s.b*.18),StageWipe(SHOWCASE_CHAPTER,screen,_Montage)*.64);
    half a=art.a*keep*(1-smoothstep(.94,1,t));
    return half4(color*a,a);
}

// 近景取战斗现场已经载入的章节原画，留出远景运动。坡面、涟漪、泥水、雪与天光都在角色背后。
half3 StageLandscape(float2 p,float2 screen,float t,bool entering,half3 key)
{
    StageField element=ElementStage(SHOWCASE_CHAPTER,screen,p,t,_Montage,entering);
    // 景别改变时远处地平线只轻微跟随镜头。宽景保留边缘的屋顶、岸线和柱廊。
    float2 q=lerp(float2(.5,.50)+(screen-.5)*float2(.96,.91),float2(.5,.48)+p*float2(.25,.33),.23);
    float foot=p.y+.38;
    half air=0;
#if SHOWCASE_CHAPTER == 1
    air=(1-smoothstep(.014,.11,abs(p.y-p.x*.56-.38+t*.35)))*.16;
#elif SHOWCASE_CHAPTER == 2
    air=smoothstep(.70,.97,sin(p.x*3.8+p.y*1.9+t*.85))*.12;
#elif SHOWCASE_CHAPTER == 3
    q.x+=sin(q.y*34-t*5)*.005;
    air=(1-smoothstep(.012,.048,abs(frac(length(float2(p.x,foot*3))*2.4-t*1.7)-.5)))*exp2(-abs(foot)*8)*.32;
#elif SHOWCASE_CHAPTER == 4
    q.x+=sin(q.y*24+t*4)*.004;
    float pool=length(float2(p.x,(foot+(entering?0:t*.15))*3.3));
    float crest=pool-lerp(.12,.83,t)+.022*sin(p.x*16+t*2);
    float ripple=(1-smoothstep(.004,.028,abs(crest)))+.44*(1-smoothstep(.005,.019,abs(crest+.064)));
    float broken=smoothstep(.27,.78,DeathNoise(p*float2(7,13)+t*.32));
    // 波峰主要扭动泥水原画，只在迎光的断弧上留下微小反射。
    q.y+=ripple*broken*.013*Envelope(t);
    air=ripple*broken*exp2(-abs(foot)*5)*.13;
#elif SHOWCASE_CHAPTER == 5
    air=(1-smoothstep(.01,.10,abs(foot+.045*sin(p.x*11))))*exp2(-abs(abs(p.x)-t*.84)*5)*.43;
#else
    float aperture=max(.025,_BeamWidth)+max(.03,_BeamGlowWidth);
    float shaft=abs(frac((p.x+p.y*.14-t*.065)/max(.5,_AuraScale))-.5);
    air=(1-smoothstep(aperture*.15,aperture,shaft))*saturate(_BeamBrightness*.28)*.18
        *smoothstep(-.65,-.65+max(.2,_BeamLength),p.y);
#endif
    float2 uv=_SceneryRect.xy + clamp(q+element.warp,.008,.992)*_SceneryRect.zw;
    half3 painting=tex2D(_StageScenery,uv).rgb;
    half value=dot(painting,half3(.29,.57,.14));
    half exposure=.72-smoothstep(.32,1.8,length(p*float2(.67,1)))*.38;
    half contact=exp2(-p.x*p.x*12-foot*foot*180)*.50;
    half3 landscape=lerp(value*(.33+key*.58),painting,.79)*exposure;
    landscape=lerp(landscape,element.color,saturate(element.density));
    landscape=lerp(landscape,element.color*.68+key*.11,element.front*.73);
    return landscape*(1-contact)+lerp(key,_Primary.rgb,.25)*air*Envelope(t);
}

// 近角色的尾光取原画轮廓和武器，背景按真实场景租约取样。两者由同一入退场时钟驱动。
half4 PortraitRoom(v2f i,float2 p,float2 screen,float t,bool entering)
{
    half env=smoothstep(0,.10,t)*(1-smoothstep(.87,1,t));
    float2 direction=normalize(WeaponPivot()-.5);
    half offAxis=saturate(dot(p,direction)*.42+.50);
    half vignette=smoothstep(.25,1.75,length(p*float2(.72,1.0)));
    half room=env*(.28+.36*vignette);
    half3 key=KeyColor();
    half3 base=lerp(half3(.028,.030,.065),key*.13,offAxis*.70)*(room);
    if (_SceneryRect.z > 0)
    {
        room=env;
        base=StageLandscape(p,screen,t,entering,key)*room;
#if SHOWCASE_CHAPTER == 3
        // 水线以下只映当前角色的真实帧，受同一水流扭曲。卷进漩心后倒影也散去。
        if (p.y < -.31 && abs(p.x)<.72 && p.y> -1.14)
        {
            half4 water=FieldTile(3,p*float2(1.2,2.8)+float2(t*.17,-t*.23));
            float2 reflected=float2(.5+p.x,-.16-p.y)+(water.rg-.5)*float2(.12,.057);
            float2 pose=entering?ArrivalCoordinates(reflected,t):ExitCoordinates(reflected,t);
            half4 image=PortraitSource(i,pose);
            half shore=smoothstep(.0,.10,-.31-p.y)*(1-smoothstep(.64,1.10,-p.y));
            half light=entering ? smoothstep(0,.15,t) : 1-smoothstep(.40,.81,t);
            half mirror=image.a*shore*(.29+.23*water.b)*light;
            base=lerp(base,(image.rgb*half3(.48,.76,.89)+key*.09)*room,mirror);
        }
#endif
    }
    if(max(abs(p.x),abs(p.y))>.72 || env<.001) return half4(base,room);
    float2 q=p+.5;
    float2 sampleUV=entering ? ArrivalCoordinates(q,t) : ExitCoordinates(q,t);
    float2 flow=entering ? direction : -direction;
#if SHOWCASE_CHAPTER == 3
    flow=float2(-p.y,p.x)*1.8;
#elif SHOWCASE_CHAPTER == 4
    flow=entering ? float2(1,.16) : float2(.18,-1);
#elif SHOWCASE_CHAPTER == 5
    flow=entering ? float2(.15,1) : float2(.32,-1);
#elif SHOWCASE_CHAPTER == 6
    flow=float2(sin(p.y*6+t*3)*.46,1);
#endif
    float phase=entering ? sin(3.14159*saturate(t/.78)) : smoothstep(.11,.83,t);
    float2 trailUV=sampleUV-flow*phase*(.038+.035*sin(p.y*17+t*5));
    half4 field=BossSurfaceData(trailUV);
    half inside=1-smoothstep(.455,.497,max(abs(trailUV.x-.5),abs(trailUV.y-.5)));
    half band=1-smoothstep(.055,.19,abs(field.a-.52));
    half3 pigment=PortraitSource(i,trailUV).rgb;
    half grain=smoothstep(.35,.76,DeathNoise(trailUV*(22+_Detail)-flow*t*4));
    // 只让正在接光或断开的武器边缘留下尾迹。已经沉没的半边身体不会在空气中留一整圈空壳。
    float boundary=entering ? ArrivalOrder(trailUV,field)-lerp(-.18,1.15,smoothstep(.035,.75,t))
                            : ExitOrder(trailUV,field)-lerp(-.16,1.19,smoothstep(.12,.98,t));
    half activeEdge=1-smoothstep(.035,.23,abs(boundary));
    half wake=band*inside*env*phase*activeEdge*(.055+field.b*.56)*(.24+.76*grain);
    return half4(base*(1-wake)+lerp(pigment,key,.72)*wake,room+wake*(1-room));
}

fixed4 ShowcaseFrag(v2f i) : SV_Target
{
    float t=saturate(_Progress);
    float2 screen=StageScreenUV(i.vertex);
    if (_BattleSurge > .5)
    {
        // 正式技能镜头保持可操控。只在代表招式首击渲染这一小段，中心留出走位和危险格。
        float2 p=(screen-.5)*float2(_ScreenParams.x/max(1,_ScreenParams.y),1);
        StageField element=ElementStage(SHOWCASE_CHAPTER,screen,p,t,float4(1,0,0,0),false);
        half envelope=smoothstep(0,.12,t)*(1-smoothstep(.38,1,t));
        half edge=smoothstep(.19,.94,length(p*float2(.88,1.18)));
        float2 distanceUV=(screen-_BattleOrigin.xy)*float2(_ScreenParams.x/max(1,_ScreenParams.y),1);
        float travel=length(distanceUV);
#if SHOWCASE_CHAPTER == 3 || SHOWCASE_CHAPTER == 4
        travel=length(distanceUV*float2(.81,1.35));
#elif SHOWCASE_CHAPTER == 5
        travel=max(abs(distanceUV.y),abs(distanceUV.x)*.866+abs(distanceUV.y)*.5);
#elif SHOWCASE_CHAPTER == 6
        travel=abs(distanceUV.x)+abs(distanceUV.y);
#endif
        half shock=1-smoothstep(.013,.076,abs(travel-lerp(.04,1.90,t)));
        element.color+=KeyColor()*shock*.54;
        half alpha=saturate(element.density*(.25+.63*edge)+shock*.21)*envelope;
        return half4(element.color*alpha,alpha);
    }
    float2 uv=DeathLocal(i.texcoord);
    if (_Overlay>.5) return PortraitRoom(i,(uv-.5)*_ShellScale,screen,t,_Arrival>.5);
    if (_Arrival>.5) return ArrivalBody(i,uv,screen,t);
    return ExitBody(i,uv,screen,t);
}
