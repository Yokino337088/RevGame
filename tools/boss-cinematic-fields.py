"""烘焙远征六章的分层舞台光场。源图由固定种子和几何笔画生成，各章的 RGBA 通道按自己的材质解读。"""
import argparse
import io
from pathlib import Path
import numpy as np
from PIL import Image, ImageDraw

SIZE = 384
OUTPUT = Path(__file__).resolve().parents[1] / "RevGame_Client/UnityProject/RevGame.Unity/Assets/GameRes/Material/Combat/BossCinematicFields.png"
yy, xx = np.mgrid[:SIZE, :SIZE]
U, V = (xx+.5)/SIZE, 1-(yy+.5)/SIZE
TAU = 2*np.pi


def noise(rng, cells, u=U, v=V):
    """周期格点噪声，供流场平移时绕回同一张图，避免在屏幕边缘看见接缝。"""
    grid = rng.random((cells, cells))
    x, y = u*cells, v*cells
    ix, iy = np.floor(x).astype(int), np.floor(y).astype(int)
    fx, fy = x-ix, y-iy
    fx, fy = fx*fx*(3-2*fx), fy*fy*(3-2*fy)
    a = grid[iy%cells,ix%cells]*(1-fx) + grid[iy%cells,(ix+1)%cells]*fx
    b = grid[(iy+1)%cells,ix%cells]*(1-fx) + grid[(iy+1)%cells,(ix+1)%cells]*fx
    return a*(1-fy)+b*fy


def cloud(rng, u=U, v=V):
    """从大块云团到细纤维的四级尺度，在烘焙阶段完成混合。"""
    return .45*noise(rng,4,u,v)+.29*noise(rng,9,u,v)+.17*noise(rng,21,u,v)+.09*noise(rng,53,u,v)


def cells(rng, count, u=U, v=V):
    """最近与次近中心的距离差形成连续胞壁。第三个输出给同一碎片一个稳定的材质值。"""
    seeds = .12+.76*rng.random((count,count,2))
    value = rng.random((count,count))
    x,y=u*count,v*count
    bx,by=np.floor(x).astype(int),np.floor(y).astype(int)
    nearest=np.full(U.shape,10.)
    second=nearest.copy()
    identity=np.zeros_like(U)
    for i in (-1,0,1):
        for j in (-1,0,1):
            ix,iy=bx+i,by+j
            px,py=seeds[iy%count,ix%count].transpose(2,0,1)
            dist=(ix+px-x)**2+(iy+py-y)**2
            new=dist<nearest
            second=np.where(new,nearest,np.minimum(second,dist))
            identity=np.where(new,value[iy%count,ix%count],identity)
            nearest=np.minimum(nearest,dist)
    return np.sqrt(nearest), np.sqrt(second)-np.sqrt(nearest), identity


def dust(rng, count, spikes=False):
    """不同亮级的点在各自小窗口烘焙，亮星有窄十字衍射芒，微粒保留软边。"""
    image=np.zeros((SIZE,SIZE))
    for i in range(count):
        x,y=rng.integers(0,SIZE,2); bright=i<max(4,count//20)
        radius=rng.uniform(1,1.9) if bright else rng.uniform(.22,.82)
        n=11 if bright and spikes else 6
        ys,xs=np.mgrid[-n:n+1,-n:n+1]; xs=xs+rng.uniform(-.45,.45);ys=ys+rng.uniform(-.45,.45)
        value=np.exp(-(xs*xs+ys*ys)/(2*radius*radius))
        if spikes and bright:
            value+=.56*np.exp(-abs(xs)*2.4-abs(ys)*.34)+.50*np.exp(-abs(ys)*2.5-abs(xs)*.36)
        rows=(y+np.arange(-n,n+1))%SIZE;cols=(x+np.arange(-n,n+1))%SIZE
        image[np.ix_(rows,cols)]=np.maximum(image[np.ix_(rows,cols)],value*(1 if bright else rng.uniform(.27,.8)))
    return np.clip(image,0,1)


def astral(rng):
    """R 星云尘带，G 弯曲的带电细丝，B 恒星和星芒，A 星际暗尘。"""
    swirl=cloud(rng)
    flow=cloud(rng,U+.17*swirl,V+.14*np.sin(TAU*U)+.10*swirl)
    lane=np.sin(TAU*(V-U+.14*np.sin(TAU*U)+.18*(flow-.5)))
    dustband=np.exp(-lane*lane*4.0)*(.35+.9*flow)
    filament=np.power(.5+.5*np.cos(TAU*(V*4-U*3+1.75*flow)),13)*(.24+.76*dustband)
    return dustband,filament,dust(rng,420,True),cloud(rng,U-.14*swirl,V+.23*swirl)


def solar(rng):
    """R 炽热对流颗粒，G 日冕纤维，B 微耀斑，A 用于热折射的温度起伏。"""
    warp=cloud(rng)
    shear=noise(rng,13)
    _,edges,cell=cells(rng,42,U+.052*warp+.021*shear,V+.027*np.sin(TAU*U+2.5*shear))
    # 温度在颗粒内部也有层次，较暗的对流缝被湍流打散。
    grain=.34*(1-np.exp(-edges*5.2))+.36*cell+.30*noise(rng,35,U+.04*warp,V-.03*shear)
    flame=cloud(rng,U+.27*warp+.09*np.sin(TAU*V),V+.15*warp)
    threads=(.5+.5*np.sin(TAU*(U*5+V+2.3*flame)))**7
    return grain,threads,np.clip((flame-.55)*3,0,1)**2,flame


def lake(rng):
    """R、G 存两股水流的正负偏移，B 是多尺度焦散交网，A 是水面碎光。"""
    swell=cloud(rng); skew=cloud(rng,V,U)
    _,edges,_=cells(rng,9,U+.15*swell,V+.19*skew)
    _,fine,_=cells(rng,16,U-.10*skew,V+.09*swell)
    caustic=np.maximum(np.exp(-edges*25),.45*np.exp(-fine*28))
    glints=(.5+.5*np.sin(TAU*(V*17+.8*np.sin(TAU*U)+3*swell)))**16
    return swell,skew,caustic,glints*noise(rng,11)


def marsh(rng):
    """R 泥浆旋纹，G 沼气和湿雾密度，B 不同口径的泡膜，A 破裂后的污泥与微生物亮点。"""
    oil=cloud(rng);curl=cloud(rng,U+.25*oil,V-.33*oil)
    marbling=.5+.5*np.sin(TAU*(U*2-V+2.15*curl))
    bubbles=np.zeros_like(U); patches=noise(rng,5)
    for _ in range(36):
        x,y=rng.random(2);r=rng.uniform(.007,.053)
        dx=(U-x+.5)%1-.5;dy=(V-y+.5)%1-.5;rr=np.sqrt(dx*dx+dy*dy)
        rim=np.exp(-((rr-r)/(.002+r*.085))**2)
        bubbles=np.maximum(bubbles,rim*(.38+.62*np.clip(.5+.5*(dy-dx)/r,0,1)))
    reeds=Image.new("L",(SIZE*2,SIZE*2))
    pen=ImageDraw.Draw(reeds)
    for base in (.04,.10,.18,.77,.89,.96):
        for _ in range(6):
            x=base+rng.normal(0,.023);height=rng.uniform(.15,.65);bend=rng.uniform(-.15,.14)
            path=[((x+bend*t*t)*SIZE*2,(1-height*t)*SIZE*2) for t in np.linspace(0,1,15)]
            for k in range(14):
                pen.line((path[k],path[k+1]),fill=200,width=max(1,int((1-k/15)*rng.uniform(3,6))))
            k=rng.integers(7,12);px,py=path[k];sign=rng.choice((-1,1))
            pen.polygon([(px,py),(px+sign*9,py-5),(px+sign*rng.uniform(12,25),py-19)],fill=159)
    rooted=np.asarray(reeds.resize((SIZE,SIZE),Image.Resampling.LANCZOS))/255.
    return marbling*.74+.26*curl,cloud(rng,U+.12*curl,V+.14*oil),bubbles,np.maximum(rooted,dust(rng,60)*patches*.22)


def polar(rng):
    """R 雾凇枝晶，G 冰裂边，B 冰棱切面，A 是前后景风雪的雪粒种子。"""
    paper=Image.new("L",(SIZE*2,SIZE*2))
    draw=ImageDraw.Draw(paper)
    def limb(x,y,angle,length,depth):
        end=(x+np.cos(angle)*length,y+np.sin(angle)*length)
        draw.line((x*2,y*2,end[0]*2,end[1]*2),fill=125+depth*39,width=max(1,depth*2))
        if depth:
            for fraction in (.40,.67,.86):
                for sign in (-1,1):
                    limb(x+(end[0]-x)*fraction,y+(end[1]-y)*fraction,angle+sign*rng.uniform(.72,1.03),length*(1-fraction*.73)*.47,depth-1)
    # 从边沿扎根的大枝向内部生长，侧枝偏斜、长短不同，避免六角雪花整枚平铺。
    for x,y,angle,length in [(-.04,.12,.42,.40),(.03,1.05,-1.12,.52),(1.04,.83,3.64,.54),
                              (1.05,.16,2.54,.34),(.72,-.03,1.85,.42),(.21,.0,1.22,.25)]:
        endx,endy=x*SIZE,y*SIZE
        for j in range(3):
            axis=angle+rng.uniform(-.18,.18);span=SIZE*length*(.49-j*.10)
            limb(endx,endy,axis,span,3-j//2)
            endx+=np.cos(axis)*span;endy+=np.sin(axis)*span
    branches=np.asarray(paper.resize((SIZE,SIZE),Image.Resampling.LANCZOS),dtype=float)/255
    _,crack,facet=cells(rng,8,U+.026*np.sin(TAU*V),V+.023*np.sin(TAU*U))
    return branches,np.exp(-crack*31),facet,dust(rng,215,True)


def sanctuary(rng):
    """R 窗铅与拱筋，G 玻璃透光，B 灯尘，A 表示各块彩窗的色区。"""
    x,y=U-.5,V-.5
    r=np.hypot(x,y);theta=np.arctan2(y,x)
    ring=np.minimum.reduce([abs(r-k) for k in (.09,.135,.32,.405,.435,.455)])
    petals=abs(r-(.226+.084*np.cos(8*theta)))*.58
    inner=abs(r-(.19-.058*np.cos(8*theta)))*.73
    spokes=np.abs(np.sin(theta*8))*.11*(.5+r)
    spokes=np.where((r>.3)&(r<.44),spokes,1.)
    lead=np.exp(-np.minimum.reduce((ring,petals,inner,spokes))**2/.000033)
    segment=np.floor((theta+np.pi)/TAU*16)+np.floor(r*12)*.47
    melt=cloud(rng);streak=.5+.5*np.sin(TAU*(x*8+y*2+1.5*melt))
    glass=(.28+.52*melt+.18*streak)*(1-.80*lead)*np.clip((.47-r)*45,0,1)
    return lead,glass,dust(rng,125,True),np.clip(.5+.42*np.sin(segment*2.399)+.12*(streak-.5),0,1)


def main():
    """每章独立笔法、固定随机种子。单张线性图由出场、退场和代表技能共享。"""
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument("--check",action="store_true");args=parser.parse_args()
    sheet=Image.new("RGBA",(3*SIZE,2*SIZE))
    for i,paint in enumerate((astral,solar,lake,marsh,polar,sanctuary)):
        channels=paint(np.random.default_rng(337088+911*i))
        rgba=np.uint8(np.clip(np.stack(channels,axis=-1),0,1)*255+.5)
        assert min(rgba[:,:,c].std() for c in range(4))>3
        sheet.paste(Image.fromarray(rgba),((i%3)*SIZE,(i//3)*SIZE))
    payload=io.BytesIO();sheet.save(payload,"PNG",optimize=True)
    if args.check:
        assert OUTPUT.read_bytes()==payload.getvalue(),"舞台光场与母稿不符"
    else:
        OUTPUT.write_bytes(payload.getvalue())
    print(f"六章舞台光场 {sheet.width} × {sheet.height}，{len(payload.getvalue())} 字节")


if __name__=="__main__":
    main()
