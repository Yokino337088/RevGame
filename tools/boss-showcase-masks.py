"""烘焙六章原创纹章。R 为金属底形，G 为雕线，B 为受光切面，A 为外沿辉光。"""
from pathlib import Path
from math import cos, sin, pi
from PIL import Image, ImageDraw, ImageFilter


# 每章用 160 单位构图、四倍采样画细线，交付 192 像素一格。四周留白供运动与双线性过滤。
SIZE = 192
SCALE = 4
ROOT = Path(__file__).resolve().parents[1]
OUTPUT = ROOT / "RevGame_Client/UnityProject/RevGame.Unity/Assets/GameRes/Material/Combat/BossShowcaseMasks.png"


class Engraving:
    """保存底形、雕线和斜面三个画层，支持绕画心旋转及镜像同一笔画。"""

    def __init__(self):
        self.planes = [Image.new("L", (160 * SCALE, 160 * SCALE)) for _ in range(3)]
        self.pens = [ImageDraw.Draw(layer) for layer in self.planes]

    def points(self, coords, turn, mirror):
        """把带方向的笔画转换到画纸，以相同笔锋画对称的羽片、剑刃或冰棱。"""
        angle = turn * pi / 180
        return [(round((80 + mirror * x * cos(angle) - y * sin(angle)) * SCALE),
                 round((80 + mirror * x * sin(angle) + y * cos(angle)) * SCALE)) for x, y in coords]

    def facet(self, coords, turn=0, mirror=1, light=155):
        """同一封闭轮廓画暗金属基底和明暗相反的一个切面，再沿迎光边刻线。"""
        pts = self.points(coords, turn, mirror)
        self.pens[0].polygon(pts, fill=235)
        self.pens[2].polygon([pts[0], pts[1], pts[-1]], fill=light)
        self.pens[1].line(pts[:3], fill=245, width=3)

    def stroke(self, coords, width=1, turn=0, mirror=1, level=210):
        """细线外铺一层暗底，让明线在明亮棋面上也保留轮廓。"""
        pts = self.points(coords, turn, mirror)
        self.pens[0].line(pts, fill=180, width=round((width + 1.4) * SCALE), joint="curve")
        self.pens[1].line(pts, fill=level, width=max(1, round(width * SCALE)), joint="curve")

    def curve(self, p0, p1, p2, p3, **style):
        """贝塞尔曲线控制水纹、藤蔓和尖拱，烘焙后游戏中只需采样。"""
        coords = []
        for i in range(49):
            t = i / 48
            u = 1 - t
            coords.append(tuple(u**3*a + 3*u*u*t*b + 3*u*t*t*c + t**3*d for a,b,c,d in zip(p0,p1,p2,p3)))
        self.stroke(coords, **style)

    def finish(self):
        """用底形预烘柔光，最后一次性抗锯齿缩图，保证暗面和镂空能独立着色。"""
        glow = self.planes[0].filter(ImageFilter.GaussianBlur(2.4 * SCALE))
        return Image.merge("RGBA", (*self.planes, glow)).resize((SIZE, SIZE), Image.Resampling.LANCZOS)


def cut_star(art):
    """星剑穿过两段断轨，主刃沿对角线引导视线。"""
    for turn, length in [(-26,66), (154,51), (64,27), (244,27)]:
        art.facet([(0,-length), (6,-15), (2,-4), (0,-11), (-5,-15)], turn)
    for turn in (0,180):
        art.curve((-53,18),(-78,-15),(-6,-58),(34,-48), turn=turn, width=1.3)
        art.curve((-47,19),(-61,0),(-14,-40),(17,-45), turn=turn, width=.6)
        art.facet([(34,-53),(39,-47),(34,-40),(30,-46)], turn)
    art.facet([(0,-12),(9,0),(0,14),(-9,0)], -26)


def sun_wings(art):
    """猎弓的两翼由三层错落金羽展开，下方留出发箭方向。"""
    for side in (-1,1):
        for offset in (0,11,22):
            art.facet([(7,5+offset*.45),(22,-12+offset*.5),(69-offset*.8,-45+offset*1.5),
                       (48-offset*.7,-13+offset),(26,0+offset),(11,10+offset*.46)],mirror=side)
        art.curve((6,25),(30,29),(47,9),(57,-9), mirror=side)
    for turn in range(-66,67,22):
        art.facet([(0,-46),(2,-31),(0,-27),(-2,-31)],turn)
    art.facet([(0,-25),(11,-4),(5,9),(0,42),(-5,9),(-11,-4)])


def tide(art):
    """三瓣卷浪沿同一水眼汇聚，飞白曲线与实心水滴交错。"""
    for turn in (-15,105,225):
        art.curve((-6,-18),(-23,-34),(1,-64),(38,-48),turn=turn,width=2.6)
        art.curve((38,-48),(54,-38),(48,-14),(33,-15),turn=turn,width=1.7)
        art.curve((28,-44),(8,-49),(-6,-28),(-3,-15),turn=turn,width=1)
        art.facet([(38,-48),(49,-36),(48,-24),(41,-33),(32,-38),(17,-40)],turn)
        art.facet([(-13,-62),(-15,-53),(-20,-49),(-21,-55)],turn)
    art.facet([(0,-20),(9,-3),(6,8),(0,13),(-8,6),(-9,-3)])


def mire(art):
    """两枚毒牙之间保留空隙，弯钩和内侧短刺从低处合拢。"""
    for side in (-1,1):
        art.facet([(60,-42),(54,-13),(39,8),(18,19),(29,4),(38,-16)],mirror=side)
        art.facet([(48,-8),(43,17),(19,39),(26,19),(34,11)],mirror=side,light=95)
        art.curve((58,-47),(19,-63),(61,7),(9,22),mirror=side,width=1.6)
        art.curve((9,30),(40,27),(28,54),(6,52),mirror=side,width=1.2)
        art.facet([(16,-18),(31,-26),(24,-13),(18,-10)],mirror=side)
    art.facet([(0,-29),(8,-5),(0,13),(-8,-5)])


def ice_crown(art):
    """五根高低不同的冰柱形成冠形，前后切面在破碎时仍能读出体积。"""
    for side in (-1,1):
        art.facet([(59,-29),(48,15),(21,37),(27,17),(34,6)],mirror=side)
        art.facet([(34,-47),(35,-7),(19,24),(11,15),(19,-12)],mirror=side,light=210)
        art.stroke([(54,22),(30,42),(10,44)],mirror=side,width=1.6)
        art.facet([(58,-48),(62,-39),(58,-32),(54,-38)],mirror=side)
    art.facet([(0,-68),(12,-21),(7,11),(0,35),(-10,10),(-13,-20)],light=230)


def temple(art):
    """神殿的尖拱包住细长十字，光从中轴依次传向两侧阶梯。"""
    for side in (-1,1):
        art.curve((0,-62),(12,-42),(35,-38),(37,-21),mirror=side,width=2)
        art.stroke([(37,-21),(37,23),(24,34)],mirror=side,width=1.8)
        art.stroke([(32,-17),(32,18),(24,25)],mirror=side,width=.8)
        for row in range(3):
            y = -18 + row*10
            art.facet([(41,y),(60-row*3,y-10),(57-row*3,y-3),(42,y+6)],mirror=side)
        art.facet([(6,-11),(27,-13),(23,-7),(6,-4)],mirror=side)
    art.facet([(0,-42),(5,-17),(4,19),(0,56),(-4,19),(-5,-17)],light=235)
    art.facet([(0,-17),(9,-8),(0,2),(-9,-8)])


def main():
    """顶部依次为星、日、潮，下排为沼、冰、殿。着色器按相同顺序定位图块。"""
    sheet = Image.new("RGBA", (SIZE * 3, SIZE * 2))
    for i, engrave in enumerate((cut_star, sun_wings, tide, mire, ice_crown, temple)):
        art = Engraving()
        engrave(art)
        sheet.paste(art.finish(), ((i % 3) * SIZE, (i // 3) * SIZE))
    sheet.save(OUTPUT, optimize=True)


if __name__ == "__main__":
    main()
