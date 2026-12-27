"""从已推送的 Revolution 同一提交提取 RevPatch 扩展和配套编译器，默认只列计划。"""
import argparse
import hashlib
import io
import json
from pathlib import Path, PurePosixPath
import re
import subprocess
import tarfile


# 只同步编译器及 Unity 扩展，不复制示例、测试宿主和其他模块，更不从未提交工作树取文件。
ROOT = Path(__file__).resolve().parents[1]
SOURCE = "RevolutionFrameWork_Unity/Assets/Revolution.Patch"
TARGET = "RevGame_Client/UnityProject/RevGame.Unity/Assets/Revolution.Patch"
COMPILER = "Revolution.PatchCompiler"
RECEIPT = ROOT / "tools/UnityCI/revpatch_source.json"


def run(repo, *args):
    """读取本地 Git 对象。调用前由用户或同步流程更新 origin/main。"""
    return subprocess.check_output(["git", "-C", str(repo), *args])


def fingerprint(data):
    """同步的文件全部为文本，按仓库的 LF 计算，避免 Windows 检出 CRLF 造成误覆盖。"""
    return hashlib.sha256(data.replace(b"\r\n", b"\n")).hexdigest()


def exported_files(repo, revision):
    """按路径白名单从 Git 归档中仅取普通文本，拒绝符号链接和上级目录。"""
    archive = run(repo, "archive", "--format=tar", revision, SOURCE, SOURCE + ".meta", COMPILER)
    result = {}
    with tarfile.open(fileobj=io.BytesIO(archive)) as tree:
        for item in tree:
            if item.isdir():
                continue
            name = item.name
            if not item.isfile() or "\\" in name or ".." in PurePosixPath(name).parts:
                raise ValueError("不支持的上游对象 " + name)
            if name.startswith(COMPILER + "/"):
                path = "tools/" + name
            elif name == SOURCE + ".meta":
                path = TARGET + ".meta"
            elif name.startswith(SOURCE + "/"):
                leaf = name[len(SOURCE) + 1:]
                if leaf.split("/")[0] not in ("Editor", "Runtime", "Runtime.meta", "Editor.meta"):
                    continue
                path = TARGET + "/" + leaf
            else:
                raise ValueError("上游路径不在同步目录 " + name)
            data = tree.extractfile(item).read()
            data.decode("utf-8")
            result[path] = data
    if not all(path in result for path in (TARGET + "/Runtime/Core/RevPatch.cs", TARGET + ".meta",
                                            "tools/" + COMPILER + "/Revolution.PatchCompiler.csproj")):
        raise ValueError("上游快照缺少扩展、目录 meta 或编译器")
    return result


def sync(repo, revision, apply):
    """先完成全部本地冲突检查，再覆写变化的文本，最后更新来源记录。旧文件需要人工审查。"""
    if not re.fullmatch(r"[a-f0-9]{40}", revision):
        raise ValueError("需要 Revolution 完整的 40 位提交号")
    run(repo, "merge-base", "--is-ancestor", revision, "origin/main")
    files = exported_files(repo, revision)
    previous = json.loads(RECEIPT.read_text(encoding="utf-8"))["files"] if RECEIPT.is_file() else {}
    changed = []
    for path, source in files.items():
        target = ROOT / path
        if not target.resolve().is_relative_to(ROOT):
            raise ValueError("目标不在工程内 " + path)
        local = fingerprint(target.read_bytes()) if target.is_file() else None
        if local == fingerprint(source):
            continue
        if local != previous.get(path):
            raise ValueError("本地有未同步的修改，请保留并人工合并 " + path)
        changed.append(path)
    retired = sorted(set(previous) - set(files))
    if retired:
        raise ValueError("上游移除了文件，请核对旧文件和 .meta 后再同步 " + str(retired))
    print("源提交", revision, "快照文件", len(files), "变化", len(changed))
    for path in changed:
        print(path)
    if apply:
        for path in changed:
            target = ROOT / path
            target.parent.mkdir(exist_ok=True, parents=True)
            target.write_bytes(files[path])
        doc = {"source": revision, "files": {p: fingerprint(data) for p, data in files.items()}}
        RECEIPT.write_text(json.dumps(doc, sort_keys=True, indent=2) + "\n", encoding="utf-8", newline="\n")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--framework", type=Path, default=ROOT.parent / "RevolutionFramework")
    parser.add_argument("--source", required=True, help="已发布的 Revolution main 提交")
    parser.add_argument("--apply", action="store_true", help="通过冲突检查后落盘")
    options = parser.parse_args()
    sync(options.framework, options.source, options.apply)
