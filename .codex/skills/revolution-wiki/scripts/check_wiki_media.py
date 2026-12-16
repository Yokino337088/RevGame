"""检查 Wiki 暂存快照，兼容只签出少数页面的工作区。"""

import argparse
import subprocess
from pathlib import Path
from urllib.parse import unquote


# 文件名阻止继续引用旧地址，Git 对象号还能识别同一份 GIF 改名后的副本。
RETIRED_NAME = "settings-pause-flow"
RETIRED_BLOB = "f145ebf646ea7e2cee758a71a2b87e6ded1e70f0"


def check(root):
    """只读索引，检查全文引用、文件名和原图内容。Git 读取失败时终止。"""
    # 从索引枚举所有路径，不能只搜索本地已有的几个页面。
    entries = subprocess.check_output(["git", "ls-files", "--stage", "-z"], cwd=root)
    rejected = set()
    for record in entries.split(b"\0"):
        if not record:
            continue
        header, raw = record.split(b"\t", 1)
        name = raw.decode("utf-8")
        if header.split()[1].decode() == RETIRED_BLOB or RETIRED_NAME in unquote(name).lower():
            rejected.add(name)

    # 审查当前提交将发布的正文，避免历史记录中的已删除引用导致误报。
    matches = subprocess.run(["git", "grep", "--cached", "-I", "-i", "-l", "-z", "-F",
                              "-e", RETIRED_NAME, "-e", RETIRED_BLOB], cwd=root, stdout=subprocess.PIPE)
    if matches.returncode not in (0, 1):
        matches.check_returncode()
    rejected.update(name.decode("utf-8") for name in matches.stdout.split(b"\0") if name)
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
        print("Wiki 暂存快照未发现已停用的无尽设置动图及其原地址。")
    return int(bool(violations))


if __name__ == "__main__":
    raise SystemExit(main())
