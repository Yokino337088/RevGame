"""从 RevGame 六章的 48 张原画烘焙局部受光数据。RGB 不是颜色，A 也不是透明度。"""
from pathlib import Path
import argparse
import io
import numpy as np
from PIL import Image, ImageFilter

ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / "RevGame_Client/UnityProject/RevGame.Unity/Assets/GameRes"
OUTPUT = ASSETS / "Material/Combat/BossShowcaseMasks.png"
CELL = 128


def soften(values, radius):
    """用与棋子像素对应的圆角尺度平滑高度。先量化再滤波，使母稿可重复生成。"""
    image = Image.fromarray(np.uint8(np.clip(values * 255 + .5, 0, 255)))
    return np.asarray(image.filter(ImageFilter.GaussianBlur(radius)), dtype=np.float32) / 255


def contour(inside):
    """在真实 Alpha 内外分别传播欧氏近似距离；十六像素外饱和，给离体碎屑留出可采样的边界。"""
    distance = np.where(inside, 18., 0.).astype(np.float32)
    for _ in range(17):
        p = np.pad(distance, 1, constant_values=18)
        cross = np.minimum.reduce((p[:-2, 1:-1], p[2:, 1:-1], p[1:-1, :-2], p[1:-1, 2:]))
        diagonal = np.minimum.reduce((p[:-2, :-2], p[2:, :-2], p[:-2, 2:], p[2:, 2:]))
        distance = np.minimum(distance, np.minimum(cross + 1, diagonal + 1.414214))
    return distance


def equipment(chapter, u, v, red, green, blue):
    """按六种武器在原画的位置及颜料识别导光面，坐标从画幅左下计。相近的脸、棋座与武器分别处理。"""
    pale = np.clip((np.minimum.reduce([red, green, blue]) - .57) * 5, 0, 1)
    gold = np.clip((red - blue - .08) * 5, 0, 1)
    cyan = np.clip((np.minimum(blue, green) - red - .07) * 5, 0, 1)
    if chapter == 1:  # 银剑、护手和胸针
        return np.maximum(pale * (u < .25) * (v > .43), gold * ((v > .74) | ((abs(u-.49)<.07) & (abs(v-.43)<.08))))
    if chapter == 2:  # 弓臂与箭头。斜向弓弦用原画暗线重建，面部描线不参与。
        shaft = (abs(v - (.62 - .28*u)) < .025) & (u < .73)
        return np.maximum.reduce((gold * ((u < .4) | (v < .35)), pale * (u < .15) * (v > .45), shaft * .78))
    if chapter == 3:  # 法杖上不同大小的水晶与帽缘有两种湿润程度
        return np.maximum(cyan * ((u < .43) | (v > .64)), .22 * (blue > red + .15) * (v > .49))
    if chapter == 4:  # 两道白刃和刀背。排除脸部和圆形底座。
        return pale * (v > .22) * (v < .63) * (abs(u-.5) < .44) * (abs(v-(.30 + .90*(u-.50)**2)) < .13)
    if chapter == 5:  # 暖色木盾前景、铆钉、头盔双角
        shield = (u < .49) & (v > .07) & (v < .86) & (red > green+.06)
        return np.maximum(shield * np.clip(.40 + (red-blue)*1.4, .38, 1), (gold + pale*.62) * (v > .80))
    # 神殿主将的杖心与叶冠传光，面颊和粉色耳朵不发光。
    return np.maximum(cyan * ((u < .36) | (v > .58)), pale * .35 * (v > .64) * (u < .72))


def body_field(image, chapter):
    """从轮廓和颜料建立浅浮雕。RG 是切线法线的横向分量，B 是武器导光程度，A 是有符号轮廓距离。"""
    rgba = np.asarray(image.convert("RGBA").resize((CELL, CELL), Image.Resampling.LANCZOS), dtype=np.float32) / 255
    red, green, blue, alpha = rgba.transpose(2, 0, 1)
    yy, xx = np.mgrid[:CELL, :CELL].astype(np.float32)
    u, v = (xx+.5)/CELL, 1-(yy+.5)/CELL
    inside = alpha >= .5
    sdf = contour(inside) - contour(~inside)
    bevel = np.clip(sdf / 11, 0, 1)
    ink = (.28*red + .53*green + .19*blue) * alpha
    metal = soften(equipment(chapter, u, v, red, green, blue) * alpha, .75)
    height = soften(bevel, 1.3)*.54 + soften(ink, 1.25)*.30 + soften(ink, 4.5)*.17 + soften(metal, 1)*.14
    dy, dx = np.gradient(height)
    nx, ny = -dx*4.8, dy*4.8
    inv_length = 1/np.sqrt(1+nx*nx+ny*ny)
    field = np.stack((.5+.5*nx*inv_length, .5+.5*ny*inv_length, metal, .5+np.clip(sdf,-16,16)/32), axis=-1)
    return Image.fromarray(np.uint8(np.clip(field*255+.5, 0, 255)))


def main():
    """每行一章，每列一帧；空白位置也保留原坐标，Shader 能沿原图边界向外取样。"""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true", help="只核对正式纹理与当前原画烘焙的字节")
    args = parser.parse_args()
    chapters = sorted(p for p in (ASSETS/"Art/Boss").glob("Chapter*") if p.is_dir())
    assert len(chapters) == 6
    sheet = Image.new("RGBA", (8*CELL, 6*CELL))
    for chapter, folder in enumerate(chapters, 1):
        frames = sorted(folder.glob("*_Idle_*.png"))
        assert len(frames) == 8 and folder.name.startswith(f"Chapter{chapter:02}")
        for index, source in enumerate(frames):
            with Image.open(source) as art:
                sheet.paste(body_field(art, chapter), (index*CELL, (chapter-1)*CELL))
    buf = io.BytesIO()
    sheet.save(buf, "PNG", optimize=True)
    if args.check:
        assert OUTPUT.read_bytes() == buf.getvalue(), "纹理与原画不符，请重新烘焙"
    else:
        OUTPUT.write_bytes(buf.getvalue())
    print(f"{sheet.width} × {sheet.height}，48 帧角色表面，{len(buf.getvalue())} 字节")


if __name__ == "__main__":
    main()
