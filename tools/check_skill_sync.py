"""离线核对 RevGame 的共享技能，更新基线时比对已审核的 Revolution 分发目录。"""

import argparse
import hashlib
import json
import subprocess
import sys
from pathlib import Path


# 基线与人工维护的差异清单分开，生成命令不会自动放行新增差异。
ROOT = Path(__file__).resolve().parents[1]
SKILLS = ROOT / ".codex/skills"
LOCK = SKILLS / "revolution.lock.json"
OVERRIDES = SKILLS / "revolution.overrides.json"


def git(root, *args):
    """读取指定仓库的索引路径和提交信息，不访问远端。"""
    return subprocess.check_output(["git", "-C", str(root), *args]).decode("utf-8")


def inventory(folder):
    """按入库路径读取当前文件，排除项目专属入口和未入库的构建缓存。"""
    result = {}
    for name in git(folder, "ls-files", "-z", "--", ".").split("\0"):
        if not name or "/" not in name or name.startswith("revgame-development/"):
            continue
        data = (folder / name).read_bytes()
        if b"\0" not in data:
            data = data.replace(b"\r\n", b"\n")
        result[name] = hashlib.sha256(data).hexdigest()
    if "revolution-workflow/SKILL.md" not in result:
        raise SystemExit(f"缺少分发入口 {folder}")
    return result


def fingerprint(files):
    """把相对路径和文件内容一起计入摘要，避免文件移动或缺失漏检。"""
    return hashlib.sha256(json.dumps(files, sort_keys=True).encode()).hexdigest()


def compare_source(repo, local, overrides):
    """使用干净的已提交插件导出，逐文件拦截未登记差异和已经过期的例外。"""
    if git(repo, "status", "--porcelain", "--untracked-files=no", "--", "Skills", "Plugin"):
        raise SystemExit("请先完成框架技能和插件的提交，以免基线指向其他内容")
    subprocess.run([sys.executable, "Plugin/package_plugins.py", "--check"], cwd=repo, check=True)
    source = inventory(repo / "Plugin/revolution/skills")
    changed = {key for key in source.keys() | local.keys() if source.get(key) != local.get(key)}
    unexpected = changed.symmetric_difference(overrides)
    if unexpected:
        raise SystemExit("请核对未登记或已过期的项目差异\n" + "\n".join(sorted(unexpected)))
    versions = {}
    for plugin in ("revolution", "revgame"):
        manifest = repo / "Plugin" / plugin / ".codex-plugin/plugin.json"
        versions[plugin] = json.loads(manifest.read_text("utf-8"))["version"]
    return {"commit": git(repo, "rev-parse", "HEAD").strip(), "plugins": versions,
            "export": fingerprint(source), "project": fingerprint(local),
            "overrides": fingerprint(overrides)}


def main():
    """日常与 CI 只读核对。只有指定本机源仓库且明确更新时才写基线。"""
    sys.stdout.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, help="Revolution 主仓库根目录")
    parser.add_argument("--update", action="store_true", help="审核差异后更新版本和摘要")
    args = parser.parse_args()
    if args.update and not args.source:
        parser.error("--update 需要 --source")
    subprocess.run([sys.executable, str(SKILLS / "revolution-workflow/scripts/check_links.py"),
                    str(SKILLS)], check=True)
    local = inventory(SKILLS)
    overrides = json.loads(OVERRIDES.read_text("utf-8"))
    if args.source:
        candidate = compare_source(args.source.resolve(), local, overrides)
        if args.update:
            LOCK.write_bytes((json.dumps(candidate, indent=2) + "\n").encode())
    lock = json.loads(LOCK.read_text("utf-8"))
    if args.source and candidate != lock:
        raise SystemExit("源版本或内容与锁定基线不同，请审查同步范围")
    if fingerprint(local) != lock["project"] or fingerprint(overrides) != lock["overrides"]:
        raise SystemExit("共享技能或差异清单已变化，请按 .codex/skills/README.md 核对来源")
    print(f"已核对 {len(local)} 个文件，{len(overrides)} 项登记差异，来源 {lock['commit']}")


if __name__ == "__main__":
    main()
