"""按需检查本次暂存的 Wiki 变更，普通发布无需执行。"""

import argparse
import subprocess
from pathlib import Path
from urllib.parse import unquote


# 文件名阻止继续引用旧地址，Git 对象号还能识别同一份 GIF 改名后的副本。
RETIRED_NAME = "settings-pause-flow"
RETIRED_BLOB = "f145ebf646ea7e2cee758a71a2b87e6ded1e70f0"


def check(root):
    """只比较暂存变更的元数据，读取本次页面的新版本，不读取媒体内容。"""
    # 禁止相似度检测，防止重命名比对触发部分克隆下载旧图。改名后的文件按新增检查。
    raw = subprocess.check_output(
        ["git", "diff", "--cached", "--raw", "-z", "--no-abbrev", "--no-renames",
         "--no-ext-diff", "--diff-filter=AMT", "--"], cwd=root)
    entries = iter(raw.split(b"\0")[:-1])
    rejected = set()
    for header, path in zip(entries, entries):
        _, mode, _, blob, _ = header.split()
        name = path.decode("utf-8")
        if blob.decode() == RETIRED_BLOB or RETIRED_NAME in unquote(name).lower():
            rejected.add(name)
        # 只读暂存的正文对象，跳过图片、视频、符号链接和子模块。
        if not mode.startswith(b"100") or Path(name).suffix.lower() not in {
            ".md", ".markdown", ".mdown", ".rst", ".adoc", ".asciidoc", ".textile", ".org", ".txt", ".html"
        }:
            continue
        page = subprocess.check_output(["git", "cat-file", "blob", blob.decode()], cwd=root)
        text = unquote(page.decode("utf-8", errors="replace")).lower()
        if RETIRED_NAME in text or RETIRED_BLOB in text:
            rejected.add(name)
    return sorted(rejected)


def main():
    """收取独立 Wiki 仓库路径，有遗留引用或文件时返回非零退出码。"""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("wiki", type=Path)
    args = parser.parse_args()
    violations = check(args.wiki)
    for path in violations:
        print(f"请移除已停用的过曝光无尽设置动图或引用　{path}")
    if not violations:
        print("本次 Wiki 暂存变更未发现已停用的无尽设置动图及其原地址。")
    return int(bool(violations))


if __name__ == "__main__":
    raise SystemExit(main())
