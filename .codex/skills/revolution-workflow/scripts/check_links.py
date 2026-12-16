"""检查指定技能树的本地 Markdown 文件链接，离线列出全部失效位置。"""

import argparse
import re
import sys
from pathlib import Path
from urllib.parse import unquote


def check_links(root):
    """检查行内文件链接。忽略围栏内的示例、外部地址和页内锚点。"""
    if not any(root.glob("*/SKILL.md")):
        raise SystemExit(f"缺少技能入口 {root}")
    failures = []
    for path in sorted(root.rglob("*.md")):
        fence = None
        for number, line in enumerate(path.read_text("utf-8-sig").splitlines(), 1):
            marker = re.match(r"^\s*(```+|~~~+)", line)
            if marker:
                if not fence:
                    fence = marker[1]
                elif marker[1].startswith(fence):
                    fence = None
                continue
            if fence:
                continue
            for match in re.finditer(r"\]\((?:<([^>]+)>|([^\s)]+))", line):
                target = re.split(r"[?#]", match[1] or match[2], maxsplit=1)[0]
                if not target or re.match(r"^(?:[a-zA-Z][\w+.-]*:|//)", target):
                    continue
                if not (path.parent / unquote(target)).exists():
                    failures.append(f"{path}:{number} -> {target}")
    return failures


def main():
    """源目录、插件导出和项目副本共用入口，任何失效路径都阻止发布。"""
    sys.stdout.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("roots", nargs="+", type=Path)
    failures = [item for root in parser.parse_args().roots for item in check_links(root)]
    if failures:
        raise SystemExit("\n".join(failures))
    print("技能本地链接检查通过")


if __name__ == "__main__":
    main()
