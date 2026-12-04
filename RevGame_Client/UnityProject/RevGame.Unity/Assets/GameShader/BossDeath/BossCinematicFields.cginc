// 六章原创舞台场。三列两行，每格 384 像素；读一次得到四份可独立运动、着色或折射的数据。
#ifndef REVGAME_CINEMATIC_FIELDS
#define REVGAME_CINEMATIC_FIELDS
sampler2D _StageFields;

float2 StageScreenUV(float4 pixel)
{
    float2 uv=pixel.xy/_ScreenParams.xy;
#if UNITY_UV_STARTS_AT_TOP
    uv.y=1-uv.y;
#endif
    return uv;
}

float2 FieldRotate(float2 p,float angle)
{
    float s,c;
    sincos(angle,s,c);
    return float2(c*p.x-s*p.y,s*p.x+c*p.y);
}

half4 FieldTile(float chapter,float2 uv)
{
    float id=chapter-1;
    float2 cell=float2(fmod(id,3),1-floor(id/3));
    return tex2D(_StageFields,(cell+clamp(frac(uv),.0014,.9986))/float2(3,2));
}

// 颜色在自身密度下合入环境；warp 改变真实章节原画的采样位置；front 是经过相机与角色之间的物质。
struct StageField
{
    half3 color;
    half density;
    float2 warp;
    half front;
};

// 彗核和渐细的长尾沿同一条弧线移动，左右两段速度不同，观众可以看见星河的流向。
half RunningComet(float2 p,float time,float offset)
{
    float head=lerp(-1.48,1.48,frac(time+offset));
    float behind=head-p.x;
    float y=.25*p.x+.12*sin(p.x*2.7+offset*9)+offset*.50-.21;
    float width=lerp(.002,.015,saturate(behind/.38));
    half tail=exp2(-abs(p.y-y)/width)*saturate(1-behind/.45)*smoothstep(-.012,.012,behind);
    half nucleus=exp2(-length(float2(behind,p.y-y)) * 154);
    return tail*.67+nucleus;
}

// 每章切镜由不同的运动遮掩。最近切点的本地进度可正向播放，入场和退场分别来自各自的分镜表。
half StageWipe(float chapter,float2 uv,float4 montage)
{
    float axis=uv.x;
    if(chapter<1.5) axis=uv.x*.68+uv.y*.32;
    else if(chapter<2.5) axis=length((uv-float2(.76,.68))*float2(1.15,1))*.89;
    else if(chapter<3.5) axis=uv.y+.045*sin(uv.x*10);
    else if(chapter<4.5) axis=(1-uv.y)*.65+uv.x*.35;
    else if(chapter<5.5) axis=abs(uv.x-.5)*1.37+(1-uv.y)*.31;
    else axis=abs(uv.x-.5)*1.75+uv.y*.14;
    if(fmod(montage.w,2)<.5) axis=1-axis;
    return (1-smoothstep(.045,.37,abs(axis-lerp(-.20,1.20,montage.z))))*montage.y;
}

StageField ElementStage(float chapter,float2 uv,float2 world,float t,float4 montage,bool entering)
{
    StageField f;
    f.warp=0;
    f.front=0;
    half wipe=StageWipe(chapter,uv,montage);
    float aspect=_ScreenParams.x/max(1,_ScreenParams.y);
    float2 plane=(uv-.5)*float2(aspect,1);
    float beat=entering?t:t*1.18;
    float2 drift=world*.095;
    if(chapter<1.5)
    {
        // 两层星河速度不同。暗尘切开星带；靠近镜头的星点沿弧线擦过银刃。
        float2 bend=FieldRotate(plane+drift,-.42+.24*sin(beat*2.5)+.53*length(plane));
        half4 far=FieldTile(1,bend*float2(.61,.79)+float2(.23-beat*.20,.19+beat*.09));
        half4 near=FieldTile(1,bend*float2(1.32,1.04)+float2(.29-beat*.52,.31+beat*.19));
        half lane=saturate(far.r*1.23-far.a*.22);
        half strands=near.g*(.22+.78*lane);
        half stars=saturate(far.b*1.28+near.b*(.55+.35*sin(beat*12+near.a*8)));
        half3 cloud=lerp(half3(.065,.18,.43),half3(.47,.15,.62),far.a);
        f.color=half3(.012,.019,.083)+cloud*lane+half3(.18,.63,.91)*strands;
        f.color+=lerp(half3(.53,.80,1),half3(1,.86,.66),near.a)*stars*1.5;
        f.color+=half3(.51,.80,1)*RunningComet(plane+drift,beat*.95,.12)
                +half3(.93,.63,.34)*RunningComet(FieldRotate(plane,-.21),beat*.68,.68)*.72;
        f.color+=half3(.20,.49,.78)*wipe*(.28+.72*near.g);
        f.density=saturate(.74+.19*lane+.10*stars);
        f.front=wipe*(.23+.65*near.g);
        f.warp=(near.rg-.5)*(.003+.007*wipe);
    }
    else if(chapter<2.5)
    {
        // 对流颗粒沿阳面流动。日珥越过日面边沿，热浪扭动远处原画。
        float2 sun=(uv-float2(.76-.10*beat,.71+.035*sin(beat*4)))*float2(aspect,1)+drift*.28;
        float radius=length(sun);
        half4 plasma=FieldTile(2,sun*2.85+float2(.32+beat*.13,.27-beat*.08));
        half4 air=FieldTile(2,plane*float2(.78,.52)+drift+float2(beat*.04,-beat*.22));
        float disk=.213+.018*sin(beat*4);
        float edge=radius-disk;
        half limb=exp2(-abs(edge)*46);
        half corona=exp2(-max(0,edge)*10)*smoothstep(-.012,.027,edge);
        half arc=corona*plasma.g*(.55+.45*cos(atan2(sun.y,sun.x)*11+beat*5));
        half body=1-smoothstep(-.016,.008,edge);
        half heat=air.g*exp2(-abs(uv.y-.50)*2.6);
        half hemisphere=sqrt(saturate(1-dot(sun,sun)/(disk*disk)));
        half ember=saturate(.06+plasma.r*.58+plasma.g*.21+hemisphere*.28);
        f.color=lerp(half3(.35,.064,.012)+half3(.50,.18,.02)*heat,
                     lerp(half3(.87,.17,.021),half3(1.25,.97,.48),ember),body);
        f.color+=half3(.82,.46,.08)*(limb*.70+arc*1.4+corona*.34)+wipe*half3(.58,.23,.035);
        f.density=saturate(.28+body*.70+corona*.50+heat*.24+wipe*.26);
        f.warp=float2(air.a-.5,air.g-.35)*(.026+.031*corona+.025*wipe);
        f.front=wipe*(.36+.58*plasma.g);
    }
    else if(chapter<3.5)
    {
        // 水面有传播中的长波与细焦散。距离水平线越近，波纹越密、反射越平。
        float horizon=.59+.032*sin(plane.x*3+beat*2);
        float depth=saturate(horizon-uv.y);
        half4 normal=FieldTile(3,float2(plane.x*.75,uv.y*1.14)+drift+float2(.12+beat*.16,.32-beat*.10));
        half4 net=FieldTile(3,plane*float2(.85,1.55)+drift*.52+(normal.rg-.5)*.28+float2(-beat*.07,beat*.14));
        half water=smoothstep(-.10,.06,horizon-uv.y);
        half longWave=.5+.5*sin(uv.y*25+normal.r*7-beat*7+plane.x*2.1);
        half caustic=net.b*(.27+.73*longWave)*(.45+.55*water);
        float waterDist=length(float2(plane.x+.14,(uv.y-.31)*2.7));
        half rings=pow(saturate(.5+.5*cos(waterDist*39-beat*10+normal.r*2.9)),12)*exp2(-waterDist*1.9)*water;
        f.color=lerp(half3(.055,.26,.43),half3(.045,.43,.50),normal.g)+half3(.37,.73,.70)*caustic;
        f.color+=half3(.52,.84,.90)*(net.a*(.42+water*.52)+rings*.43);
        f.density=.22+.31*water+.21*caustic+wipe*.20;
        f.warp=(normal.rg-.5)*(.032+.07*depth)+float2(0,(longWave-.5)*(.005+.018*wipe));
        f.front=wipe*(.30+.63*net.b);
    }
    else if(chapter<4.5)
    {
        // 泥浆、泡膜和低悬雾各有速度。污泥在低处黏连，近景的雾先从画边掠过。
        half4 mud=FieldTile(4,plane*float2(.72,.88)+drift+float2(-beat*.13,.41+beat*.06));
        half4 mist=FieldTile(4,plane*float2(.81,.47)+drift*.46+(mud.rg-.5)*.21+float2(beat*.19,.22-beat*.045));
        half low=smoothstep(-.08,.77,1-uv.y);
        half fog=smoothstep(.31,.78,mist.g+.17*low)*(.22+.70*low);
        half membrane=mud.b*low*(.52+.48*sin(beat*7+mud.a*10));
        half oil=pow(saturate(mud.r),3)*low;
        f.color=lerp(half3(.081,.065,.035),half3(.215,.232,.075),oil);
        f.color=lerp(f.color,half3(.16,.355,.235)+half3(.071,.03,.107)*mist.r,fog);
        half reeds=FieldTile(4,float2(uv.x+.021*sin(beat*4+uv.y*3),uv.y*.90)).a*low;
        f.color+=half3(.24,.42,.16)*membrane;
        f.color=lerp(f.color,half3(.025,.055,.049),saturate(reeds*1.12));
        f.density=saturate(.21+low*.20+fog*.33+membrane*.18+wipe*(.20+.31*mist.g));
        f.warp=float2(mud.r-.48,mist.g-.50)*(.023*low+.018*wipe);
        f.front=wipe*saturate(reeds+.70*smoothstep(.18,.76,mist.g+low*.18));
    }
    else if(chapter<5.5)
    {
        // 霜沿屏幕边缘结枝，冰面裂隙折射背景。远处极光和前景斜雪沿相反方向移动。
        half4 frost=FieldTile(5,plane*float2(.92,1.08)+drift+float2(.41,.37));
        half4 wind=FieldTile(5,plane*float2(1.35,1.20)+float2(beat*.58,-beat*.72));
        float2 edge=min(uv,1-uv)*float2(aspect,1);
        float reach=.105+.11*sin(beat*3.14)+.13*wipe;
        half ice=1-smoothstep(reach-.026,reach+.11,min(edge.x,edge.y)+frost.b*.080);
        half lace=frost.r*ice*smoothstep(.02,.45,beat+frost.b*.26);
        half aurora=exp2(-abs(uv.y-(.76+.079*sin(plane.x*4.2+beat*2)))*10)*(.37+.63*frost.b);
        f.color=lerp(half3(.04,.15,.30),half3(.27,.61,.80),ice*(.40+.59*frost.b));
        f.color+=half3(.17,.58,.44)*aurora+half3(.66,.88,1)*(lace*.95+frost.g*ice*.45+wind.a*.84);
        f.density=saturate(.31+ice*.42+lace*.24+aurora*.14+wind.a*.39);
        f.warp=(frost.bg-.45)*ice*(.018+wipe*.018);
        f.front=wipe*(.24+.68*frost.r);
    }
    else
    {
        // 彩窗在远处偏离角色中轴。玻璃的透射色投向地板，灯尘只有进入光束时才显亮。
        float2 glassUV=(uv-float2(.25+.07*beat,.71))*float2(aspect,1)*1.73+drift*.20+.5;
        half4 glass=FieldTile(6,clamp(glassUV,.003,.997));
        half aperture=1-smoothstep(.425,.475,length(glassUV-.5));
        float projected=plane.x+.38*uv.y-.17*beat;
        half4 shaft=FieldTile(6,float2(projected*.70+.53,.42+.09*sin(uv.y*2.8+beat)));
        half4 motes=FieldTile(6,plane*1.12+float2(-beat*.073,beat*.18)+drift*.28);
        half bars=shaft.g*(.37+.63*uv.y);
        half3 stained=lerp(half3(.13,.38,.73),half3(.24,.76,.62),smoothstep(.04,.38,glass.a));
        stained=lerp(stained,half3(1,.60,.18),smoothstep(.44,.86,glass.a));
        half3 window=lerp(stained*(.57+.77*glass.g),half3(.14,.105,.087),glass.r*.86);
        // 两侧石柱延伸到台阶，彩窗的颜色沿倾斜的光束投到地面，建立窗、空气和地板三层深度。
        float2 arch=glassUV-.5;
        half jamb=(1-smoothstep(.014,.038,abs(abs(arch.x)-.45)))*(1-smoothstep(-.01,.14,arch.y));
        half shaft1=exp2(-abs(plane.x+(.5-uv.y)*.53+.29)*18);
        half shaft2=exp2(-abs(plane.x+(.5-uv.y)*.42+.15)*27);
        half beam=(shaft1+shaft2*.65)*smoothstep(.06,.65,uv.y);
        float2 floorUV=float2(.5+(plane.x+.18)*.84,.48+(uv.y-.18)*2.75)+drift*.12;
        half4 floorGlass=FieldTile(6,clamp(floorUV,.002,.998));
        half floorLight=(1-smoothstep(.09,.39,uv.y))*floorGlass.g;
        f.color=lerp(half3(.23,.16,.10)+half3(.75,.50,.19)*bars,window,aperture);
        f.color=lerp(f.color,half3(.19,.16,.17),jamb*.82);
        f.color+=half3(1,.88,.56)*(motes.b*(.16+bars*.74+beam*.55)+aperture*glass.g*.29+beam*.56)
                +lerp(half3(.19,.44,.52),half3(.84,.53,.17),floorGlass.a)*floorLight*.84;
        f.density=saturate(.21+.56*aperture+.32*bars+beam*.23+floorLight*.19+jamb*.32+wipe*.20);
        f.warp=float2(shaft.g-.4,glass.g-.4)*.004;
        f.front=wipe*(.24+.65*shaft.g);
    }
    return f;
}

// 只有当前原帧的导光材质和很窄的受光轮廓吃到元素光。脸部仍由原颜料描述表情。
half3 ElementOnBody(float chapter,float2 uv,half4 surface,float t,half3 key)
{
    half4 f=FieldTile(chapter,uv*float2(1.26,1.04)+float2(-t*.41,t*.22));
    half event=0;
    if(chapter<1.5) event=f.g*.68+f.b;
    else if(chapter<2.5) event=f.r*.40+f.g*.65;
    else if(chapter<3.5) event=f.b*.88+f.a*.35;
    else if(chapter<4.5) event=f.r*.34+f.b*.84;
    else if(chapter<5.5) event=f.r*.86+f.g*.51;
    else event=f.g*.78+f.b*.59;
    half bevel=1-smoothstep(.03,.16,abs(surface.a-.53));
    return key*event*(surface.b*.85+bevel*.13);
}
#endif
