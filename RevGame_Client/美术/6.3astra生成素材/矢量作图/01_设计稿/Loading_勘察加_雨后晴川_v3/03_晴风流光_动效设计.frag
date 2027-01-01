// 雨后晴川 V3  ·  晴风流光  ·  GLSL ES 1.00
// 画布以左上角为原点。所有位移以 1920 × 1080 的设计像素计。
// 图层使用预乘透明度，先天空、虹、山、薄雾，再河、岸和四层枝叶。
// uPhase 在 12 秒内走过 2π。uEffects 依次控制阳光、流水、风和彩虹。
precision highp float;
varying vec2 vUV;
uniform sampler2D uSky;      // 0..577 为天空，山脊存放在原坐标向下 425 像素处
uniform sampler2D uMist;     // 沿山腰的独立薄雾
uniform sampler2D uRiver;    // 远谷和带有火山倒影的水面
uniform sampler2D uShore;    // 真实岸线、树干和近岸岩石
uniform sampler2D uBirch;    // 上方桦树叶，下方野燕麦和疏草
uniform sampler2D uFlowers;  // 上方是前景蕨与白花，下方是中景柳兰
uniform sampler2D uLight;    // 矢量遮罩 01，扇区、日晕、彩虹和水域
uniform sampler2D uWind;     // 矢量遮罩 02，树梢、坡面、双排波峰和草簇
uniform vec4 uEffects;
uniform float uPhase;
uniform float uMotion;
const vec2 px = vec2(1.0/1920.0,1.0/1080.0);
const float rev = 0.15915494309;
const vec2 sun = vec2(478.0,345.0);
const vec2 bow = vec2(1070.0,936.0);

// 保持半透明花瓣、叶缘和雾边本色。
vec3 over(vec3 under, vec4 top)
{
    return under*(1.0-top.a)+top.rgb;
}


// 旋转采样方向，画面其余部分不跟随。
vec2 spin(vec2 v, float r)
{
    vec2 z = vec2(cos(r),sin(r));
    return vec2(dot(v,z),dot(v,vec2(-z.y,z.x)));
}

// 大扇区每轮顺时针走 36 度，细束在云隙中小幅往复。
vec3 morning(vec3 sky, vec2 p, float t, float weight, out float valley)
{
    valley=0.0;
    vec2 d=p-sun;
    float r=length(d);
    if (weight<0.001 || r>778.0 || r<62.0) return sky;
    float daylight=smoothstep(70.0,85.0,r)*(1.0-smoothstep(568.0,772.0,r));
    vec2 fan=spin(d,t*0.1+0.045)*0.325;
    float first=texture2D(uLight,(vec2(266.)+fan)*px).a;
    float second=texture2D(uLight,(vec2(266.)+spin(d,0.253+0.044*sin(t))*0.32)*px).a;
    float pulse=0.86+0.14*sin(t*2.0-0.4+d.x*0.007);
    float shafts=(first*0.48 + second*0.18)*pulse*daylight;
    float aura=0.0;
    if (r<198.0)
    {
        aura=texture2D(uLight,(vec2(739.,260.)+spin(d,t/3.0)*0.98)*px).a;
        aura*=(1.0-smoothstep(173.,197.,r))*(0.8+0.2*cos(t*2.0));
    }
    float light=weight*(shafts+0.42*aura);
    // 让亮部偏向象牙白，保留蓝天和云脚的色相。
    vec3 warmed=mix(sky,vec3(1.,0.997,0.841),light);
    warmed+=weight*shafts*vec3(.062,.039,.018);
    valley=shafts*weight*(1.0-smoothstep(270.,550.,r));
    return warmed;
}

// 沿水汽形成的真实虹带滑过。微小径向偏移带出内外圈密度差。
vec3 spectrum(vec3 sky,vec2 p,float t,float weight)
{
    vec2 d=p-bow;
    float r=length(d);
    float along=atan(d.x,-d.y);
    float roll=cos(t-6.55*along+1.8);
    float crest=smoothstep(-.29,.99,roll);
    float drift=weight*(4.6*sin(t-3.8*along)+1.12*sin(2.*t+5.1*along));
    vec2 sampleAt=p-d/max(1.,r)*drift;
    vec4 prism=texture2D(uLight,sampleAt*px);
    // 约束流光与色散在弧内，不跨过雪山山脊。
    float spread=smoothstep(.08,.49,prism.a);
    float level=1.+weight*(-.20+.25*sin(2.*t-3.8*along)+.70*crest);
    float lum=dot(prism.rgb,vec3(.25,.6,.15));
    vec3 chroma=prism.rgb+weight*(prism.rgb-vec3(lum))*(.17+.15*crest);
    vec3 tinted=sky*(1.-prism.a*level)+level*chroma;
    float edge=1.0-smoothstep(1.6,7.8,abs(r-826.-drift));
    float pearl=weight*spread*crest*(.065+.2*edge);
    return mix(tinted,vec3(1.,1.,.89),pearl);
}

// 同一阵风沿河岸从左向右走。叶梢、燕麦、柳兰、蕨叶的相位稍有滞后。
float gust(vec2 p,float t,float delay)
{
    float s=t-delay;
    float x=p.x+0.36*p.y;
    float wave=s*2.0-x*.0072;
    float packet=.55+.45*smoothstep(-.87,.7,sin(s-x*.0042+.08));
    return packet*(.18+.67*sin(wave)+.27*sin(4.*s-x*.0137+.9)
                    +.125*sin(6.*s-.036*p.x-.019*p.y));
}

// 由根部到花尖逐渐弯曲，第二分量表示受风时穗头轻微下垂。
vec2 bend(float g,float a)
{
    return vec2(a*g,abs(a)*(.118*g*g+.042*g));
}

// 湖面上的两次小涟漪，按岸边透视压扁，回到起点前完全消退。
float ring(vec2 d,float age,float size)
{
    vec2 q=d*vec2(1.,5.55);
    float r=size*age*(2.-age);
    float dist=length(q)-r;
    float rim=1.-smoothstep(.5,5.1,abs(dist));
    rim+=.49*(1.-smoothstep(1.,5.75,abs(dist+18.)));
    float edge=.71+.29*sin(q.x*.076+q.y*.045);
    return rim*edge*smoothstep(.01,.14,age)*(1.-smoothstep(.22,.81,age));
}

// 遮罩中的两排笔触沿主流和回水移动，带边缘淡出，避免采样到旁边的图层。
float brush(vec2 flow,float row)
{
    vec2 f=fract(flow);
    float fade=smoothstep(0.,.045,f.y)*(1.0-smoothstep(.955,1.,f.y));
    return texture2D(uWind,vec2(f.x,(row+(f.y-.5)*47.)*px.y)).a*fade;
}

// 日照形成断续的碎金。高亮只停留在若干个波峰上。
float glitter(vec2 p,vec2 center,float phase,float k)
{
    vec2 d=(p-center-vec2(19.*sin(phase),3.8*sin(phase-1.1)))/k;
    float line=exp(-abs(d.x)*.059-abs(d.y)*.89);
    float crossRay=exp(-abs(d.x)*.87-abs(d.y)*.22);
    float halo=exp(-dot(d,d)*.005);
    return (line+.75*crossRay+.21*halo)*smoothstep(-.39,.99,cos(phase));
}

// 水平方向有细小的来流，主波由远向近展开。透视使远处的波长、波幅变小。
vec3 river(vec3 base,vec2 p,float t,float weight,float light)
{
    if (p.y<533.0 || p.y>973.0) return over(base,texture2D(uRiver,vUV));
    float mask=texture2D(uLight,vUV).a;
    float depth=smoothstep(600.,839.,p.y);
    float lake=mask*weight*smoothstep(608.,653.,p.y);
    float creek=mask*weight*(1.-smoothstep(597.,614.,p.y));
    float loop=t*rev;
    float x=p.x;
    float y=p.y-610.;
    // 空间坐标先弯曲再传播，避开等距直线和整张倒影一起抖动。
    float path=y*(.218-.000295*y)+.78*sin(x*.013-t)+.61*sin(x*.004+1.7);
    float broad=sin(path-4.*t);
    float ripple=sin(.403*y-6.*t+1.39*sin(x*.021-2.*t)+broad*.63);
    float crossWave=sin(.141*y+x*.011-3.*t+.72*sin(path*.7));
    vec2 warp=vec2(5.4*broad+1.41*ripple+2.2*crossWave,
                   .61*ripple+1.93*crossWave+1.34*broad)*(.52+.55*depth);
    vec2 fine=vec2(3.2*sin(t*3.+p.y*.53),.41*cos(t*2.+x*.04));
    vec2 uv=(p+warp*lake+fine*creek)*px;
    vec3 rgb=over(base,texture2D(uRiver,uv));
    if (lake<.0001 && creek<.0001) return rgb;
    if (creek>.0)
    {
        float thread=smoothstep(.48,1.,sin(x*.035+y*.18-t*3.));
        rgb=mix(rgb,vec3(1.,1.,.9),creek*thread*.69);
    }
    if (lake<.001) return rgb;
    float tilt=.037*sin(x*.013-t)+.022*sin(.024*x+.15*y-3.*t);
    float field=y*(.024-.000031*y)+tilt;
    float crest=brush(vec2((x+29.*broad)/1919.,field-loop*2.),453.);
    float reflected=brush(vec2((x+34.*crossWave)/1919.,field*1.61-loop*3.),505.);
    float high=smoothstep(.21,.98,broad);
    float low=smoothstep(.2,1.,-crossWave);
    float bands=(.047+.073*high)*(.76+.24*sin(x*.041+4.*t));
    rgb=mix(rgb,vec3(.021,.322,.36),low*lake*.136);
    rgb=mix(rgb,vec3(.84,1.,.88),lake*(bands+.49*crest+.31*reflected));
    float trail=max(0.,1.-length((p-vec2(543.+26.*sin(t),741.))/vec2(280.,190.)));
    float spark=glitter(p,vec2(532.,677.),3.*t+.3,.96)
               +glitter(p,vec2(676.,713.),4.*t+3.6,1.)
               +glitter(p,vec2(429.,744.),3.*t+1.9,1.23)
               +glitter(p,vec2(565.,760.),4.*t+.8,1.42)
               +glitter(p,vec2(504.,805.),3.*t+4.8,1.46)
               +glitter(p,vec2(912.,705.),2.*t+5.5,.94)
               +glitter(p,vec2(1276.,785.),2.*t+1.5,.71);
    spark+=trail*((.17+.49*high)*crest+.24*reflected+.24*smoothstep(.82,.992,ripple));
    rgb=mix(rgb,vec3(1.,.993,.8),min(1.,spark*lake*(.71+.43*light)));
    float circles=ring(p-vec2(1343.,775.),fract(loop+.09),114.)
                 +ring(p-vec2(784.,814.),fract(loop+.62),92.);
    return mix(rgb,vec3(.87,1.,.92),.72*lake*circles);
}


void main()
{
    vec2 p=vUV/px;
    vec4 fx=uMotion*uEffects;
    float t=uPhase;
    float glade=0.;
    vec3 c=texture2D(uSky,vec2(p.x,min(573.0,p.y))*px).rgb;
    if (p.y<577.0)
    {
        c=morning(c,p,t,fx.x,glade);
        if (p.x>951. && p.y<491.) c=spectrum(c,p,t,fx.w);
    }
    if (p.y>165. && p.y<636.)
    {
        vec4 hill=texture2D(uSky,(p+vec2(0.,425.))*px);
        c=over(c,hill);
        c=mix(c,vec3(1.,.932,.682),glade*hill.a*.54);
    }
    if (p.y>304. && p.y<490.)
    {
        float mist=16.*sin(t+p.y*.006)+4.*sin(2.*t+p.x*.002);
        vec2 roll=vec2(mist,.97*sin(t+p.x*.004))*fx.z;
        c=over(c,texture2D(uMist,(p-roll)*px));
    }
    c=river(c,p,t,fx.y,fx.x);
    c=over(c,texture2D(uShore,vUV));
    if (p.y>518. && p.y<742. && fx.x+fx.z>0.)
    {
        vec2 slopeAt=p*vec2(.439,.8)+vec2(761.,-283.);
        float slope=texture2D(uWind,slopeAt*px).a;
        float moving=smoothstep(.21,1.,sin(t*3.0-p.x*.022+p.y*.087+.6*sin(t-p.x*.038)));
        float meadow=0.;
        if (p.x<847.)
        {
            // 让与天空同角度的光束掠过左岸。只照亮坡面，树干与近岸石块保持原色。
            vec2 fromSun=spin(p-sun,.1*t+.045)*.393;
            meadow=texture2D(uLight,(vec2(266.)+fromSun)*px).a;
        }
        c=mix(c,vec3(1.,.943,.57),slope*(moving*.22*fx.z+meadow*.26*fx.x));
    }
    if (p.y<428. && (p.x<740. || p.x>1627.))
    {
        // 画幅最外侧不做越界采样，保留叶片切入画面的自然轮廓。
        float inside=smoothstep(0.,38.,min(p.x,1920.-p.x))*smoothstep(0.,22.,p.y);
        float tip=texture2D(uWind,vUV).a*fx.z*inside;
        float air=gust(p,t,-.24);
        vec2 push=vec2(10.6*air,4.7*air+1.69*sin(3.*t+p.x*.021))*tip;
        vec4 leaf=texture2D(uBirch,(p-push)*px);
        float rim=pow(max(0.,sin(t*3.-p.x*.019+p.y*.028)),3.0);
        leaf.rgb+=tip*leaf.a*rim*vec3(.085,.062,.006);
        c=over(c,leaf);
    }
    if (p.y>532. && (p.x<683. || p.x>1234.))
    {
        float dist=min(p.x,1920.-p.x);
        float safeWind=fx.z*smoothstep(0.,60.,dist);
        float q=texture2D(uWind,vUV).a*safeWind;
        float h=p.y-.36*dist;
        float air=gust(p,t,0.);
        vec2 oats=bend(air,17.4*q*(1.-smoothstep(610.,818.,h)));
        c=over(c,texture2D(uBirch,(p-oats)*px));
        float stalk=gust(p+vec2(14.,0.),t,.19);
        float force=(1.-smoothstep(642.,891.,h))*q;
        vec2 petal=bend(stalk,13.3*force);
        c=over(c,texture2D(uFlowers,(p-petal)*px));
        if (p.y>707.)
        {
            float near=gust(p,t,.46);
            float root=1.-smoothstep(752.+dist*.25,1044.,p.y);
            vec2 fern=bend(near,8.4*safeWind*root*(.39+.61*q));
            c=over(c,texture2D(uFlowers,(p-vec2(0.,600.)-fern)*px));
        }
    }
    gl_FragColor=vec4(c,1.);
}
