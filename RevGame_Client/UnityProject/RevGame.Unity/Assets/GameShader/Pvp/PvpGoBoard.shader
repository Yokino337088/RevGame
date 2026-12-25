// 九路围棋在云水纹枰和象牙金格之间切换；每格中心对应一个规则落点，规则数据只由GoCore上传。
// 一个面片、共享材质、81点参数块；所有呼吸光都是表现，不参与提子或死活判定。
Shader "RevGame/Pvp/IvoryGoBoard"
{
    Properties
    {
        [NoScaleOffset] _InkBoard("云水纹枰",2D)="white" {}
        [HideInInspector] _InkWave("墨迹进度与主题",Vector)=(1,1,0,0)
        _Ivory("象牙白棋盘",Color)=(.95,.91,.81,1)
        _Gold("神殿金线",Color)=(.70,.51,.24,1)
        _EyeTex("双眼图集",2D)="white" {}
        [NoScaleOffset] _JingYuPair("静玉棋子（左黑右白）",2D)="black" {}
        [HideInInspector] _AnalysisPoint("鸦鸦建议点",Float)=-1
        [HideInInspector] _ExpansionAnchor("扩张锚点格号",Float)=-1
        [HideInInspector] _ExpansionOrigins("可选扩张的左下格号",Vector)=(-1,-1,-1,-1)
        [HideInInspector] _ExpansionAdvice("建议左下格与推荐棋格",Vector)=(-1,-1,0,0)
    }
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" }
        Cull Off ZWrite On Blend Off
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float4 _Cells[81], _Marks[81];
            float4 _Ivory, _Gold, _EyeUv;
            sampler2D _EyeTex, _InkBoard;
            #include "PvpInkWave.cginc"
            // 两枚静玉共用一张带透明投影的贴图，整盘沿用同一个材质。
            sampler2D _JingYuPair;
            float _Clock, _ShowHints, _ShowTerritory, _Selected, _Last, _Turn, _ScoreProgress;
            struct V { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; };
            V vert(appdata_base v)
            {
                V o; o.pos=UnityObjectToClipPos(v.vertex); o.uv=v.texcoord; return o;
            }
            float Line(float d,float w)
            {
                // 最近交叉点坐标在半格处跳变，导数必须限宽，否则半格边界会画出额外的假棋线。
                return 1-smoothstep(w,w+max(min(fwidth(d),.02),.003),abs(d));
            }
            float Disk(float d,float r)
            {
                return 1-smoothstep(r,r+max(min(fwidth(d),.02),.003),d);
            }
            float _ComputerPreview, _ComputerLand, _ComputerDrop;
            float _AnalysisPoint, _AnalysisStarted;
            // 锚点与四个左下格使用同一行序格号。负数表示未选择或方向不可用。
            float _ExpansionAnchor;
            float4 _ExpansionOrigins;
            // x、y 为同一条已校验建议的左下格、锚点格。负数关闭标记。
            float4 _ExpansionAdvice;
            // 黑白各两行常量：左下坐标、锚点、进度，以及原四格棋色。
            float4 _ExpansionMotion[2], _ExpansionOldColors[2];

            // 输入是整数格号。先确定行，再相减得到精确列，避免浮点取余的误差把边界格排除。
            float2 CellCoordinates(float index)
            {
                float row=floor((index+.25)/9);
                return float2(index-row*9,row);
            }

            // 平滑并集把靠近的己方液滴连成一体，作用宽度以格距为单位。
            float MeltTogether(float a, float b, float width)
            {
                float overlap=max(0,width-abs(a-b))/width;
                return min(a,b)-overlap*overlap*width*.25;
            }

            // 青瓷和墨玉共用光照方向，终态沿液面保留淡金包边。
            float3 CarvedStone(float side, float2 local, float halfSize, float distance)
            {
                float2 q=local/max(halfSize,.1);
                float lift=saturate(1-dot(q,q)*.6);
                float2 highlightPoint=q+float2(.35,-.40);
                float highlight=exp(-dot(highlightPoint,highlightPoint)*4.8);
                float rim=exp(-abs(distance+.025)*27);
                float3 dark=lerp(float3(.023,.047,.053),float3(.10,.18,.19),lift)+highlight*.20;
                float3 ivory=lerp(float3(.52,.55,.54),float3(.89,.91,.86),lift)+highlight*.09;
                return lerp(side<1.5?dark:ivory,float3(.72,.54,.26),rim*.28);
            }

            // 四格共用以格距为单位的圆形液面。圆从锚点长到四格中心，半径接近一整格。
            float3 DrawExpansionStone(float3 col, float2 positionOnBoard, float2 origin, float side, bool dead, bool scoring)
            {
                float2 center=origin+.5;
                float2 local=positionOnBoard-center;
                const float fullRadius=.973;
                float extent=fullRadius;
                float surface=length(local)-extent;
                float gleam=0;
                int slot=side<1.5?0:1;
                float4 motion=_ExpansionMotion[slot];
                UNITY_BRANCH if(motion.w>=0 && all(abs(origin-motion.xy)<.1) && !scoring)
                {
                    float age=motion.w;
                    float growth=smoothstep(0,.86,age);
                    float absorption=smoothstep(.12,.77,age);
                    float2 anchor=CellCoordinates(motion.z);
                    float2 movingCenter=lerp(anchor,center,growth);
                    extent=lerp(.395,fullRadius,growth);
                    local=positionOnBoard-movingCenter;
                    surface=length(local)-extent;
                    float pulse=sin(age*UNITY_PI);
                    [unroll] for(int corner=0;corner<4;corner++)
                    {
                        float before=_ExpansionOldColors[slot][corner];
                        float2 stonePoint=origin+float2(corner%2,corner/2);
                        if(before>.5 && !all(abs(stonePoint-anchor)<.1))
                        {
                            float2 pulled=lerp(stonePoint,movingCenter,absorption*.83);
                            float2 drop=positionOnBoard-pulled;
                            float radius=lerp(.395,.04,absorption);
                            float dropDistance=length(drop)-radius;
                            if(abs(before-side)<.1)
                            {
                                surface=MeltTogether(surface,dropDistance,lerp(.045,.23,pulse));
                            }
                            else
                            {
                                float coverage=(1-smoothstep(0,.02,dropDistance))*(1-absorption);
                                col=lerp(col,CarvedStone(before,drop,radius,dropDistance),coverage);
                                gleam=max(gleam,exp(-abs(dropDistance)*18)*sin(absorption*UNITY_PI));
                            }
                        }
                    }
                    // 低幅扰动只在短暂过渡中出现，终态不再持续晃动。
                    float wave=sin(local.x*14+local.y*11-age*13);
                    surface+=wave*.024*pulse;
                    gleam+=exp(-abs(surface+.026)*22)*pulse*(.23+.19*wave);
                }

                float opacity=dead?.37:1;
                float body=(1-smoothstep(0,.018,surface))*opacity;
                col*=1-exp(-abs(surface-.030)*17)*.10*opacity;
                col=lerp(col,CarvedStone(side,local,extent,surface),body);
                col+=float3(.32,.78,.76)*gleam*.53;
                if(dead && !scoring)
                {
                    col=lerp(col,float3(.76,.15,.17),max(Line(local.x-local.y,.025),Line(local.x+local.y,.025))*Disk(length(local),.54));
                }
                return col;
            }

            // 流光铺在整格内，距离方形边缘决定亮边。数值只控制画面，不参与落子规则。
            float3 MagicTile(float3 baseColor, float2 p, float edge, float clock, bool incoming)
            {
                float wave = .5 + .5 * sin(p.x * 17 + p.y * 12 - clock * 7 + sin(p.y * 15 + clock * 3));
                float veins = pow(wave, 4);
                float rim = Line(edge - .43, .028);
                float3 glow = incoming ? float3(1,.86,.38) : float3(1,.085,.12);
                float3 tint = incoming ? float3(.85,.39,.075) : float3(.64,.025,.05);
                float inside = 1 - smoothstep(.45,.50,edge);
                return lerp(baseColor, lerp(tint, glow, saturate(veins*.8+rim)), inside*(.56+.36*rim));
            }

            // 蓝紫的整格光晕、扩散环与角标只为当前建议着手计算，棋子和气口仍在其上绘制。
            float3 AnalysisTile(float3 baseColor, float2 p, float edge, float r, float age)
            {
                float reveal = smoothstep(0,.22,age);
                float breath = .65+.35*sin(age*5);
                float sweep = frac(age*.85);
                float ring = Line(r-lerp(.10,.46,sweep),.022)*(1-sweep);
                float corner = Line(edge-.42,.021)*smoothstep(.22,.35,min(abs(p.x),abs(p.y)));
                float diamond = Line(abs(p.x)+abs(p.y)-.23,.018);
                float fill = (1-smoothstep(.32,.49,edge))*(.46+.16*breath);
                float3 violet = lerp(baseColor,float3(.26,.19,.69),fill*reveal);
                float3 border = lerp(violet,float3(.36,.26,.85),corner*reveal);
                return lerp(border,float3(.65,.93,1),saturate(ring*.95+diamond*breath)*reveal);
            }

            // 沿用领地描边的缓慢流光。坐标为格距，clock 为秒。
            float TerritoryFlow(float2 positionOnBoard, float clock)
            {
                return .65+.35*sin(clock*3-positionOnBoard.x*1.5-positionOnBoard.y);
            }

            // 以格号限定候选，与输入端按相同顺序和严格小于比较中心距离。
            // RGBA 返回高光颜色和覆盖强度。棋格共享时在两种选择的边界留出一条细缝。
            float4 ExpansionRegion(float2 positionOnBoard, float2 cellId, float clock, out float chosenOrigin)
            {
                chosenOrigin=-1;
                float2 anchor=CellCoordinates(_ExpansionAnchor);
                if(_ExpansionAnchor<0 || any(abs(cellId-anchor)>1))
                {
                    return 0;
                }

                int choice=-1;
                float2 region=0;
                float nearest=16, second=16;
                [unroll] for(int i=0;i<4;i++)
                {
                    float origin=_ExpansionOrigins[i];
                    float2 cornerCell=CellCoordinates(origin);
                    float2 relative=cellId-cornerCell;
                    if(origin>=0 && all(relative>=0) && all(relative<=1))
                    {
                        float2 delta=positionOnBoard-cornerCell-.5;
                        float distance=dot(delta,delta);
                        if(distance<nearest)
                        {
                            second=nearest;
                            nearest=distance;
                            region=delta;
                            choice=i;
                            chosenOrigin=origin;
                        }
                        else
                        {
                            second=min(second,distance);
                        }
                    }
                }
                if(choice<0)
                {
                    return 0;
                }

                // 角编号描述锚点在方块里的位置，实际生长方向与之相反。
                // 右上青绿、左上蓝、右下橙、左下紫。
                float3 tint=choice==0?float3(.025,.53,.36):choice==1?float3(.12,.32,.78):
                    choice==2?float3(.89,.35,.055):float3(.56,.16,.70);
                float3 bright=lerp(tint,float3(1,.99,.91),.66);
                float edge=max(abs(region.x),abs(region.y));
                float split=smoothstep(.018,.085,second-nearest);
                float flow=TerritoryFlow(positionOnBoard,clock);
                float frame=Line(edge-.944,.025)*(.70+.30*flow);
                float vein=.5+.5*sin(dot(positionOnBoard,float2(12,15))-clock*1.7);
                float pocket=1-smoothstep(.945,1,edge);
                float coverage=saturate(pocket*(.48+.08*vein)*(.48+.52*split)+frame*.59);
                return float4(lerp(tint,bright,saturate(frame+.11*vein)),coverage);
            }

            // 以格距计算四角星芒。每一角错开呼吸，亮起和退去都保留平滑过渡。
            float AdviceSpark(float2 region, float clock)
            {
                float2 quadrant=sign(region);
                float2 offset=abs(region-quadrant*.786);
                float pulse=.5+.5*sin(clock*2.48+dot(quadrant,float2(1.47,2.21)));
                float ray=min(offset.x+offset.y*3.8,offset.y+offset.x*3.8);
                return (1-smoothstep(.023,.127,ray))*smoothstep(.24,.92,pulse);
            }

            // 金色作为推荐区域的棋盘底色。覆盖度沿真实区域边缘渐退，保留棋盘金线与棋子本色。
            float4 ExpansionAdviceFill(float2 region, float clock)
            {
                float edge=max(abs(region.x),abs(region.y));
                float shimmer=TerritoryFlow(region,clock);
                float3 gold=lerp(float3(.94,.63,.075),float3(1,.82,.29),shimmer*.62);
                float coverage=(1-smoothstep(.935,1,edge))*(.62+.08*shimmer);
                return float4(gold,coverage);
            }

            // 区域底色在棋子下面完成，这里只叠加呼吸金框、星芒和指向扩张方向的箭头。
            float3 DrawExpansionAdviceFrame(float3 col, float2 region, float clock)
            {
                float edge=max(abs(region.x),abs(region.y));
                float breath=.70+.30*sin(clock*2.36);
                float inner=1-smoothstep(.875,.992,edge);
                float rim=Line(edge-.945,.022);
                float innerRim=Line(edge-.865,.009);
                float flow=pow(saturate(.5+.5*sin(dot(region,float2(6.1,-4.7))-clock*3.7)),4);
                float aura=exp(-abs(edge-.933)*13)*inner;
                float glint=AdviceSpark(region,clock);

                // 远角的单个箭头沿锚点向区域中心的方向指引，不盖掉棋子的主体。
                float2 direction=sign(CellCoordinates(_ExpansionAdvice.x)+.5-CellCoordinates(_ExpansionAdvice.y));
                float2 arrow=region-direction*.64;
                float forward=dot(arrow,direction)*.7071;
                float across=abs(dot(arrow,float2(-direction.y,direction.x)))*.7071;
                float arrowInk=Line(forward+across,.023)*(1-smoothstep(.135,.205,across));
                col=lerp(col,float3(.98,.58,.07),saturate(aura*.53+innerRim*.48)*breath);
                float sheen=saturate(rim*(.65+.35*flow)+glint*.89+arrowInk*.91);
                return lerp(col,lerp(float3(1,.73,.19),float3(1,.99,.78),saturate(flow+glint)),sheen*(.84+.16*breath));
            }

            // 用 Loading 漩涡的做法先扭转坐标，再扰动取色。surface 的半径为一，clock 为秒。
            // 明暗色带从整颗棋子的弧面流过，熔融高光每五秒平滑循环。
            float3 LiquidGoldStone(float2 surface, float3 normal, float stone, float clock)
            {
                float2 drift;
                sincos(clock*(2*UNITY_PI/5),drift.x,drift.y);
                float radiusSquared=saturate(dot(surface,surface));
                float turnSin, turnCos;
                sincos(.47+1.65*(1-radiusSquared)+.46*drift.x,turnSin,turnCos);
                float2 flow=float2(turnCos*surface.x-turnSin*surface.y,turnSin*surface.x+turnCos*surface.y);
                flow+=.27*sin(flow.yx*float2(3.45,4.1)+drift*float2(1.2,1.4)+float2(.8,-1.37));
                flow+=.10*sin(flow.yx*float2(6.1,5.4)+drift.yx*1.58+float2(-1.2,.5));

                // 宽的反射色带给盘中小尺寸棋子留出可辨明暗，窄高光跟随同一道弯曲纹路流动。
                float band=.5+.5*cos(dot(flow,float2(7.1,4.35))+1.08*sin(flow.y*3.1+drift.x)
                    +normal.z*1.48-drift.y*1.25);
                float rippling=.5+.5*sin(dot(flow,float2(-3.8,5.3))+drift.x*.95);
                float broad=smoothstep(.10,.87,band);
                float ribbon=smoothstep(.72,.999,band);
                float dome=saturate(dot(normal,float3(-.34,.44,.83)));
                float rim=1-normal.z;
                rim*=rim;

                // 黑棋用赤金深反射，白棋用浅香槟金。两者整面换成金属色，仍能认出本方棋色。
                float ivory=step(1.5,stone);
                float3 shade=lerp(float3(.072,.021,.005),float3(.41,.225,.067),ivory);
                float3 metal=lerp(float3(.93,.49,.082),float3(1,.78,.36),ivory);
                float3 gold=lerp(shade,metal,saturate(broad*(.70+.30*dome)+.10*dome));
                float3 gleam=lerp(float3(1,.69,.24),float3(1,.98,.82),rippling*.72+dome*.19);
                gold=lerp(gold,gleam,ribbon*(.53+.39*rippling));
                gold=lerp(gold,shade,rim*(.62-.34*broad));
                return gold;
            }

            // 保留象牙金格的原始材质参数和逐格流光。
            float3 IvoryPaper(float2 boardPoint,float2 id,float2 p,float edge,float r,float t)
            {
                float marble=sin(boardPoint.x*2.2+sin(boardPoint.y*1.8))*.012+sin(boardPoint.y*5.1+boardPoint.x*.7)*.006;
                float3 col=_Ivory.rgb+marble;
                // 与无尽StarGrid同一格面公式：金线围绕格子，棋子落在格心，不画经典交叉点与星位。
                float grid=smoothstep(.465,.49,edge);
                float rim=smoothstep(.38,.47,edge)*(1-grid);
                float angle=atan2(p.y,p.x);
                float breath=.64+.36*sin(t*.85);
                float ray=pow(saturate(.5+.5*cos(angle*8-t*.12)),14)*smoothstep(.12,.22,r)*(1-smoothstep(.38,.49,r));
                float halo=Line(r-.29,.006)*(.53+.47*sin(angle*8-t*.23));
                float diamond=Line(abs(p.x)+abs(p.y)-.36,.005);
                float shaft=pow(saturate(.5+.5*sin(boardPoint.x*.42-boardPoint.y*.68-t*.3)),8);
                float light=ray*.34+halo*.30+diamond*.16+shaft*.20+rim*(.16+breath*.08);
                col*=fmod(id.x+id.y,2)<1?1:.965;
                col=lerp(col,_Gold.rgb,grid*.78);
                col+=float3(1,.80,.36)*light*breath*.55;
                return col;
            }

            // 内格线按九等分采样。只在最外侧收进边框，避免整体缩图使边格偏移。
            float3 BoardPaper(float2 uv,float2 boardPoint,float2 id,float2 p,float edge,float r,float t)
            {
                if (_InkWave.x>=1 && _InkWave.y<.5)
                {
                    return IvoryPaper(boardPoint,id,p,edge,r,t);
                }
                float2 frame = smoothstep(.474,.5,abs(uv-.5))*sign(uv-.5);
                float2 paperUV = (12+uv*900+frame*12)/924;
                float3 paper = tex2D(_InkBoard,paperUV).rgb;
                // 淡淡的横向水光只掠过卷底，不挪动棋线。
                paper += .013*(1-smoothstep(.02,.14,uv.y))*sin(uv.x*18+uv.y*81-t*.72);
                if (_InkWave.x>=1)
                {
                    return paper;
                }
                // 无障碍四邻接网格的广度优先层号恰为曼哈顿距离，格内再由近侧向外渗透。
                float2 delta=abs(id-4);
                float layer=delta.x+delta.y;
                float spread=length(p+.28*sign(id-4))*.82;
                return InkReveal(IvoryPaper(boardPoint,id,p,edge,r,t),paper,boardPoint,layer+spread);
            }

            fixed4 frag(V input):SV_Target
            {
                float2 boardPoint=input.uv*9-.5;
                float2 id=clamp(floor(boardPoint+.5),0,8);
                float2 p=boardPoint-id;
                int index=(int)(id.y*9+id.x);
                float4 cell=_Cells[index], mark=_Marks[index];
                int largeCorner=(int)floor(mark.w*.5)-1;
                float dead=fmod(mark.w,2);
                float r=length(p), t=_Clock;
                float edge=max(abs(p.x),abs(p.y));
                float3 col=BoardPaper(input.uv,boardPoint,id,p,edge,r,t);
                // 同色空点连成片，轮廓只沿所有权交界流光。终局用同一格序号驱动扫光和右栏计数。
                bool scoring=_ScoreProgress>=0;
                float counted=step(cell.y,_ScoreProgress);
                float sweep=counted*saturate(1-(_ScoreProgress-cell.y)/4);
                float3 teal=float3(.035,.37,.40);
                float3 amber=float3(.95,.54,.11);
                if((_ShowTerritory>.5&&!scoring||scoring&&counted>.5)&&cell.z>.5)
                {
                    float3 territory=cell.z<1.5?teal:amber;
                    float2 adjacent=id+step(abs(p.yx),abs(p))*sign(p);
                    int neighbor=(int)(clamp(adjacent.y,0,8)*9+clamp(adjacent.x,0,8));
                    float border=step(.1,abs(_Cells[neighbor].z-cell.z));
                    border=max(border,step(.1,length(adjacent-clamp(adjacent,0,8))));
                    float contour=Line(edge-.44,.032)*border;
                    float hatch=.5+.5*sin((boardPoint.x+boardPoint.y*(cell.z<1.5?1:-1))*13-t*.9);
                    float flow=TerritoryFlow(boardPoint,t);
                    col=lerp(col,territory,.57+hatch*.09);
                    col=lerp(col,cell.z<1.5?float3(.25,1,.91):float3(1,.94,.54),contour*flow);
                }
                float4 expansion=0;
                float chosenOrigin=-1;
                UNITY_BRANCH if(_ExpansionAnchor>=0)
                {
                    expansion=ExpansionRegion(boardPoint,id,t,chosenOrigin);
                }
                float2 adviceRegion=0;
                bool showAdviceRegion=false;
                // 锚点选中后沿用点选命中的区域。只有推荐色块用金色取代原底色，共用格按实际可点范围分色。
                UNITY_BRANCH if(_ExpansionAdvice.x>=0 && (_ExpansionAnchor<0 || abs(chosenOrigin-_ExpansionAdvice.x)<.1))
                {
                    adviceRegion=boardPoint-CellCoordinates(_ExpansionAdvice.x)-.5;
                    showAdviceRegion=all(abs(adviceRegion)<1);
                    if(showAdviceRegion)
                    {
                        expansion=ExpansionAdviceFill(adviceRegion,t);
                    }
                }
                col=lerp(col,expansion.rgb,expansion.a);
                if(_ShowHints>.5&&cell.x<.5&&expansion.a<.01)
                {
                    if(mark.z>.5)
                    {
                        // 流光先铺底，再画气口与眼位。共用格上的黑白标记保持自己的颜色。
                        col=MagicTile(col,p,edge,t,false);
                    }
                    if(!scoring&&abs(index-_AnalysisPoint)<.1)
                    {
                        col=AnalysisTile(col,p,edge,r,max(0,t-_AnalysisStarted));
                    }
                    if(mark.x>.5)
                    {
                        // 同格兼属两边时画外黑内白；浅底上的白圈用深描边保持可读。
                        float radius=.22+.012*sin(t*4);
                        if(mark.x<1.5||mark.x>2.5)
                        {
                            float blackRing=r-radius;
                            col=lerp(col,float3(.83,.85,.87),Line(blackRing,.034));
                            col=lerp(col,float3(.04,.045,.055),Line(blackRing,.024));
                        }
                        if(mark.x>1.5)
                        {
                            float whiteRing=r-(mark.x>2.5?radius-.095:radius);
                            col=lerp(col,float3(.28,.25,.22),Line(whiteRing,.035));
                            col=lerp(col,float3(1,1,1),Line(whiteRing,.023));
                        }
                    }
                    if(cell.w>.5&&!scoring&&abs(p.x)<.33&&abs(p.y)<.22)
                    {
                        float2 localUv=p/float2(.66,.44)+.5;
                        float4 eyes=tex2D(_EyeTex,lerp(_EyeUv.xy,_EyeUv.zw,localUv));
                        col=lerp(col,eyes.rgb,eyes.a);
                    }
                }
                if(!scoring&&abs(index-_ComputerPreview)<.1)
                {
                    col=MagicTile(col,p,edge,t,true);
                }
                float stone=cell.x;
                bool liquidAdviceStone=_ExpansionAdvice.x>=0 && abs(index-_ExpansionAdvice.y)<.1 &&
                    cell.x>.5 && largeCorner<0 && dead<.5 && !scoring;
                float liquidCoverage=0;
                bool preview=abs(index-_Selected)<.1&&stone<.5;
                if(preview) stone=_Turn;
                if(stone>.5&&(!scoring||dead<.5))
                {
                    UNITY_BRANCH if(largeCorner>=0)
                    {
                        float2 origin=id-float2(largeCorner%2,largeCorner/2);
                        col=DrawExpansionStone(col,boardPoint,origin,stone,dead>.5,scoring);
                    }
                    else
                    {
                    // 棋子已经通过规则提交。这里仅把新白子从格子上方压到中心并放大，棋谱仍只有一手。
                    float drop = abs(index-_ComputerLand)<.1 ? _ComputerDrop : 1;
                    float2 stonePoint = p - float2(0,(1-drop)*.17);
                    float stoneRadius = lerp(.27,.395,drop);
                    float mask=Disk(length(stonePoint),stoneRadius);
                    float4 piece;
                    // 推荐特效仍使用原来的凸面和动态阴影，避免在静玉底图上重复投影。
                    UNITY_BRANCH if(liquidAdviceStone)
                    {
                        col*=1-Disk(length(p-float2(.035,-.055)),.42)*.22*drop;
                        piece=float4(0,0,0,mask);
                        UNITY_BRANCH if(mask>0)
                        {
                            float2 normalXY=stonePoint/(stoneRadius+.005);
                            float3 normal=float3(normalXY,sqrt(saturate(1-dot(normalXY,normalXY))));
                            piece.rgb=LiquidGoldStone(normalXY,normal,stone,t);
                        }
                        liquidCoverage=mask;
                    }
                    else
                    {
                        // 原稿每格宽 224，含描边半径约 95。先限制在本格透明留边，再选左右半图，防止落子缩放串色。
                        float2 uv=clamp(.5+stonePoint*(95.0/224.0)/stoneRadius,.003,.997);
                        uv.x=(uv.x+step(1.5,stone))*.5;
                        piece=tex2Dlod(_JingYuPair,float4(uv,0,0));
                    }
                    float opacity=preview?.38:1;
                    if(dead>.5) opacity=.35;
                    col=lerp(col,piece.rgb,piece.a*opacity);
                    if(_ShowHints>.5&&!scoring&&cell.y==1)
                    {
                        float pulse=.58+.42*sin(t*10.472);
                        col=lerp(col,float3(1,.10,.06),Line(r-.41,.027)*pulse);
                    }
                    if(_ShowHints>.5&&mark.y>.5)
                    {
                        col=lerp(col,float3(.2,.85,1),mask*(.25+.25*sin(t*4)));
                        col=lerp(col,float3(.04,.5,.7),Line(r-.35,.018));
                    }
                    if(dead>.5)
                    {
                        col=lerp(col,float3(.75,.11,.13),max(Line(p.x-p.y,.025),Line(p.x+p.y,.025))*Disk(r,.23));
                    }
                    if(abs(index-_Last)<.1)
                    {
                        col=lerp(col,float3(.95,.18,.16),Line(edge-.44,.014)*(.65+.35*sin(t*4)));
                    }
                    if(scoring&&counted>.5)
                    {
                        float3 tally=stone<1.5?float3(.32,1,.94):float3(1,.75,.27);
                        col=lerp(col,tally,Line(r-.39,.025)*(.6+.4*sweep));
                    }
                    }
                }
                if(scoring)
                {
                    if(counted>.5&&cell.z<.5&&(cell.x<.5||dead>.5))
                    {
                        col=lerp(col,float3(.46,.53,.57),.32);
                    }
                    col=lerp(col,float3(1,.94,.68),sweep*(.26+.74*Line(edge-.42,.043)));
                }
                if(abs(index-_Selected)<.1)
                {
                    col=lerp(col,float3(.1,.56,.61),Line(edge-.46,.018)*(.65+.25*sin(t*3)));
                }
                // 占用格的颜色从棋子外圈读得清，锚点中央的小环也标出重叠色块。
                if(!liquidAdviceStone && expansion.a>0 && cell.x>.5)
                {
                    float anchorRing=abs(index-_ExpansionAnchor)<.1?Line(r-.27,.027):0;
                    float ring=max(Line(r-.407,.022),anchorRing);
                    col=lerp(col,lerp(expansion.rgb,float3(1,.99,.91),.29),ring*saturate(expansion.a*1.72));
                }

                UNITY_BRANCH if(showAdviceRegion)
                {
                    // 图标和金框不会盖住推荐棋子的流金反射。
                    col=lerp(DrawExpansionAdviceFrame(col,adviceRegion,t),col,liquidCoverage);
                }
                return float4(col,1);
            }
            ENDCG
        }
    }
}
