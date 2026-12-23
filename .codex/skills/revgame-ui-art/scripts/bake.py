"""将自包含的晨光棋院 SVG 输出为评审图或正式 PNG 目录。"""
import argparse
import csv
import hashlib
import struct
import tempfile
import xml.etree.ElementTree as ET
from pathlib import Path

import resvg_py


def render(source, font, approved):
    """按根画布烘焙，保留偏移 viewBox 和二倍图，不跟随外部图片。"""
    svg = source.read_text(encoding="utf-8-sig")
    root = ET.fromstring(svg)
    if root.tag.split("}")[-1] != "svg" or not {"width", "height"} <= root.attrib.keys():
        raise ValueError(f"{source} 需要 SVG 根节点及明确的像素宽高")
    for node in root.iter():
        if node.tag.split("}")[-1] in {"image", "foreignObject", "script"}:
            raise ValueError(f"{source} 含非矢量或脚本节点，请拆分为自包含矢量稿")
        for key, value in node.attrib.items():
            if key.split("}")[-1] == "href" and not value.startswith("#"):
                raise ValueError(f"{source} 存在外部引用，请内联为路径")
    size = tuple(int(root.attrib[key].removesuffix("px")) for key in ("width", "height"))
    if min(size) < 1 or max(size) > 8192:
        raise ValueError(f"{source} 请检查画布尺寸 {size}")
    # 早期控件只有像素宽高，渲染器会沿用 SVG 默认坐标，不强制重置裁切原点。
    data = resvg_py.svg_to_bytes(svg_string=svg, font_family=font, sans_serif_family=font,
                                 skip_system_fonts="<text" not in svg)
    if struct.unpack(">II", data[16:24]) != size:
        raise ValueError(f"{source} 烘焙尺寸不一致")
    if approved and data[25] not in (4, 6):
        raise ValueError(f"{source} 缺少透明通道")
    return data, size


def main():
    """默认只生成评审稿。整批成功后再发布新目录，已存在的版本由作者保留。"""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path, help="单个 SVG 或含 SVG 的目录")
    parser.add_argument("output", type=Path, help="尚未创建的输出目录")
    parser.add_argument("--approved", action="store_true", help="已有明确拍板，输出正式切图和素材清单")
    parser.add_argument("--font", default="Microsoft YaHei", help="本机中文字体族名")
    args = parser.parse_args()
    source = args.source.resolve()
    output = args.output.resolve()
    if output.exists() or source in output.parents:
        parser.error("请使用源目录之外的新目录，避免覆盖旧版本")
    files = sorted(source.rglob("*.svg")) if source.is_dir() else [source]
    if not files or any(not f.is_file() or f.suffix.lower() != ".svg" for f in files):
        parser.error("需要有效的 SVG 文件")
    base = source if source.is_dir() else source.parent
    output.parent.mkdir(parents=True, exist_ok=True)
    rows = []
    with tempfile.TemporaryDirectory(dir=output.parent) as work:
        batch = Path(work) / "batch"
        for path in files:
            data, size = render(path, args.font, args.approved)
            relative = path.relative_to(base).with_suffix(".png")
            target = batch / relative
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(data)
            rows.append([relative.as_posix(), *size, hashlib.sha256(data).hexdigest()])
        if args.approved:
            with (batch / "素材清单.csv").open("w", encoding="utf-8-sig", newline="") as stream:
                writer = csv.writer(stream)
                writer.writerow(["PNG相对路径", "宽px", "高px", "SHA256"])
                writer.writerows(rows)
        batch.rename(output)
    print(f"{len(rows)} 张{'正式切图' if args.approved else '评审图'} → {output}")


if __name__ == "__main__":
    main()
