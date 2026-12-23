"""从 252×96 项目原件派生等高按钮，保留圆角、短高光与按下行程。"""
import argparse
from pathlib import Path
import xml.etree.ElementTree as ET

KIT = Path(__file__).resolve().parents[1] / "assets/kit/02"
ET.register_namespace("", "http://www.w3.org/2000/svg")


def resize(name, width):
    """只伸长横向中段。所有数值相对原画布，按下态遮罩与面层一起变宽。"""
    root = ET.parse(KIT / f"Base_{name}.svg").getroot()
    delta = width - int(root.get("width"))
    root.set("width", str(width))
    root.set("viewBox", f"0 0 {width} 96")
    for rect in root.findall(".//{*}rect"):
        rect.set("width", str(int(rect.get("width")) + delta))
    for line in root.findall(".//{*}path"):
        if line.get("d") != "M35 9L217 9":
            raise ValueError(f"请先核对 {name} 原稿高光路径")
        line.set("d", f"M35 9L{width - 35} 9")
    return ET.tostring(root, encoding="unicode")


def main():
    """按控件角色生成待审源稿，正式导出交给 bake.py。"""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("role", choices=["green", "vanilla", "danger"])
    parser.add_argument("width", type=int)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    if args.width < 96 or args.width > 1920:
        parser.error("此模板适用于宽 96 至 1920、高 96 的按钮")
    states = {"Normal": args.role, "Pressed": args.role + "Pressed", "Disabled": "disabled"}
    drawings = {key: resize(name, args.width) for key, name in states.items()}
    args.output.mkdir(parents=True, exist_ok=False)
    for state, svg in drawings.items():
        path = args.output / f"Button_{args.role}_{args.width}_{state}.svg"
        path.write_text(svg + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
