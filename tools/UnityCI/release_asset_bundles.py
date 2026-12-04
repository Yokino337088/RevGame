"""检测主分支待补建的资源包，并验收、汇集同一提交的三端 AB。"""

import argparse
import gzip
import hashlib
from io import BytesIO
import json
import os
from pathlib import Path
import shutil
import struct
import subprocess

import gameci_release
import release


# 复用正式出包的 Unity BuildTarget 与 StreamingAssets 目录名。
TARGETS = {platform: target for _, target, platform in gameci_release.GAMECI_TARGETS.values()}
# 流水线以仓库中 GameRes 的树和根目录 .meta 识别本轮资源版本。
ASSETS = release.PROJECT.relative_to(release.REPO) / "Assets"
RESOURCE_INPUTS = ((ASSETS / "GameRes").as_posix(), (ASSETS / "GameRes.meta").as_posix())
READABLE_MAP = "Revolution/Editor/RevResourceSystem/ResMap.txt"
PACKED_MAP = "Revolution/Resources/ResourceSystem/ResMapPacked.bytes"
# 按框架 RevResMapCodec 的 RVMP v1 读回可移植内容。gzip 自身的 OS 标记因构建环境而异。
MAP_HEADER = struct.Struct("<4siii32s")
MAX_MAP_TEXT_BYTES = 32 * 1024 * 1024
# 仅提交框架生成的公共映射与路径常量，源素材和导入设置由开发者提交。
GENERATED = (
    READABLE_MAP,
    PACKED_MAP,
    "Revolution/Generation/RevResPath.cs",
    "Revolution/Runtime/RevSoundSystem/Generated/RevSoundPath.cs",
)
# 自动补建时将资源版本加入三端现有的 BuildManifest，历史清单允许没有此字段。
INPUT_FIELD = "revGameResourceInput"
# 两个不同的 GitHub 任务用这份回执认领同一源码提交。
SOURCE_FILE = "source.txt"


def git(repo, *args):
    """读取 Git 的原始字节，路径由调用方使用正斜杠表达。"""
    return subprocess.check_output(["git", "-C", str(repo), *args])


def resource_input(repo):
    """计算本次检出中已提交的资源树与目录导入标记的指纹。"""
    tree = git(repo, "ls-tree", "-z", "HEAD", "--", *RESOURCE_INPUTS)
    if not any(row.startswith(b"040000 tree ") for row in tree.split(b"\0")):
        raise ValueError("当前提交缺少 Assets/GameRes 目录。")
    return hashlib.sha256(tree).hexdigest()


def payload_tree(repo, revision, platform):
    """旧清单没有资源版本时，只比较实际包文件的 Git 对象，不把更新时间和 .meta 当成内容更新。"""
    folder = (ASSETS / "StreamingAssets" / platform).as_posix()
    return {
        row for row in git(repo, "ls-tree", "-r", "-z", revision, "--", folder).split(b"\0")
        if row and not row.endswith((b"/BuildManifest.json", b".manifest", b".meta"))
    }


def checked_file(root, path):
    """读取候选产物前保证它是本目录内的普通文件。"""
    if not path.is_file() or release.is_link(path) or not path.resolve().is_relative_to(root.resolve()):
        raise ValueError(f"资源文件缺失或路径异常：{path}")
    return path


def verify_platform(streaming, platform):
    """用正式验包入口验证成品字节，再核对平台目录及每份文件的 Unity .meta。"""
    folder = streaming / platform
    if not folder.is_dir() or release.is_link(folder) or not folder.resolve().is_relative_to(streaming.resolve()):
        raise ValueError(f"{platform} 缺少有效发布目录。")
    checked_file(streaming, streaming / f"{platform}.meta")
    files = release.bundle_inventory(streaming, TARGETS[platform], platform)
    metas = {path.relative_to(folder).as_posix() for path in folder.rglob("*.meta")}
    if metas != {name + ".meta" for name in files}:
        raise ValueError(f"{platform} 缺少配对 .meta 或存在多余 .meta。")
    for name in metas:
        checked_file(folder, folder / name)
    for name in files:
        if name == "BuildManifest.json" or name.endswith(".manifest"):
            continue
        with (folder / name).open("rb") as stream:
            if stream.read(8) != b"UnityFS\0":
                raise ValueError(f"{platform} 文件不含 UnityFS 包头：{name}")
    return files


def missing_platforms(repo):
    """查当前 main 是否遗漏任一平台，兼容没有资源版本字段的手工交付。"""
    latest = git(repo, "log", "-1", "--first-parent", "--format=%H", "HEAD", "--", *RESOURCE_INPUTS).decode().strip()
    if not latest:
        raise ValueError("找不到 GameRes 的提交，请为检测任务检出完整历史。")
    first_parent = git(repo, "show", "-s", "--format=%P", latest).decode().split()
    before = first_parent[0] if first_parent else None
    expected_resource = resource_input(repo)
    streaming = repo / ASSETS / "StreamingAssets"
    missing = []
    for platform in TARGETS:
        try:
            verify_platform(streaming, platform)
            manifest = json.loads((streaming / platform / "BuildManifest.json").read_text(encoding="utf-8-sig"))
            if INPUT_FIELD in manifest:
                if manifest[INPUT_FIELD] != expected_resource:
                    raise ValueError("构建清单记录的 GameRes 版本已落后。")
            elif before and payload_tree(repo, before, platform) == payload_tree(repo, "HEAD", platform):
                # 查最近一次资源提交前后的成品，连续推送或稍后补交另一个平台都按当前 main 判断。
                raise ValueError("自最近一次 GameRes 变更以来没有更新实际包文件。")
        except (OSError, ValueError, TypeError, KeyError, AttributeError) as error:
            missing.append(platform)
            print(f"{platform} 需要补建：{error}")
    return missing


def prepare(platform):
    """仅在本轮构建检出准备 GameCI 编辑器版本和待替换清单，保留既有文件的 .meta。"""
    project = release.PROJECT
    version = project / "ProjectSettings/ProjectVersion.txt"
    version.write_text("m_EditorVersion: 2022.3.15f1\nm_EditorVersionWithRevision: 2022.3.15f1 (b58023a2b463)\n",
                       encoding="utf-8")
    # 原清单可能缺失或损坏。留住已有 .meta 的导入身份，收集时只认本轮新清单所列文件。
    manifest = project / "Assets/StreamingAssets" / platform / "BuildManifest.json"
    if manifest.exists() or manifest.with_suffix(".json.meta").exists():
        if manifest.exists():
            checked_file(project / "Assets", manifest)
        manifest.write_text(json.dumps({"platform": TARGETS[platform], "bundles": []}), encoding="utf-8")


def stage(repo, platform, candidate):
    """检查框架刚发布的同目标产物，只上传其清单所属文件、配对 .meta 及公共映射。"""
    assets = repo / ASSETS
    if git(repo, "status", "--porcelain", "--untracked-files=all", "--", *RESOURCE_INPUTS):
        raise ValueError("构建期间 GameRes 的源文件或导入标记发生变化，请先提交资源制作结果。")
    streaming = assets / "StreamingAssets"
    built = assets.parent / "AssetBundles" / platform / "BuildManifest.json"
    published = checked_file(streaming, streaming / platform / "BuildManifest.json")
    if checked_file(assets.parent, built).read_bytes() != published.read_bytes():
        raise ValueError(f"{platform} 尚未通过 RevAB 发布本轮构建。")
    manifest, files = release.bundle_manifest_inventory(streaming, TARGETS[platform], platform)
    folder = candidate / "StreamingAssets" / platform
    folder.mkdir(parents=True, exist_ok=False)
    shutil.copyfile(checked_file(streaming, streaming / f"{platform}.meta"), folder.with_suffix(".meta"))
    for name in files:
        for relative in (name, name + ".meta"):
            path = folder / relative
            path.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(checked_file(streaming / platform, streaming / platform / relative), path)
    manifest[INPUT_FIELD] = resource_input(repo)
    (folder / "BuildManifest.json").write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n",
                                               encoding="utf-8", newline="\n")
    verify_platform(candidate / "StreamingAssets", platform)
    for relative in GENERATED:
        output = candidate / relative
        output.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(checked_file(assets, assets / relative), output)
    (candidate / SOURCE_FILE).write_bytes(git(repo, "rev-parse", "HEAD"))
    print(f"{platform} 已核对 {len(files)} 份清单文件及配对 .meta。")


def canonical_text(data):
    """按 RevResMapCodec 统一 BOM 与换行，使用规范的文本比较跨系统输出。"""
    return data.removeprefix(b"\xef\xbb\xbf").replace(b"\r\n", b"\n").replace(b"\r", b"\n")


def verify_packed_map(path, expected_text):
    """验框架压缩副本的长度、格式、摘要和解压正文，再与公共映射逐字节比较。"""
    packed_size = path.stat().st_size
    if not MAP_HEADER.size < packed_size <= MAP_HEADER.size + MAX_MAP_TEXT_BYTES + 65536:
        raise ValueError(f"压缩资源映射大小无效：{path}")
    packed = path.read_bytes()
    magic, version, text_size, compressed_size, digest = MAP_HEADER.unpack_from(packed)
    payload = packed[MAP_HEADER.size:]
    if (magic != b"RVMP" or version != 1 or not 0 < text_size <= MAX_MAP_TEXT_BYTES
            or len(payload) != compressed_size or hashlib.sha256(payload).digest() != digest):
        raise ValueError(f"压缩资源映射格式、长度或摘要无效：{path}")
    with gzip.GzipFile(fileobj=BytesIO(payload)) as stream:
        contents = stream.read(text_size + 1)
    if len(contents) != text_size or contents != expected_text:
        raise ValueError(f"压缩资源映射与公共资源映射正文不一致：{path}")


def install(repo, artifacts, source):
    """先验齐三个同源候选与公共映射，再只替换 Git 发布检出的对应路径。"""
    if git(repo, "rev-parse", "HEAD").decode().strip() != source:
        raise ValueError("产物源码与本轮发布检出不一致。")
    expected_input = resource_input(repo)
    candidates = {platform: artifacts / f"RevGame-AB-{platform}-{source}" for platform in TARGETS}
    for platform, candidate in candidates.items():
        if checked_file(artifacts, candidate / SOURCE_FILE).read_text(encoding="utf-8").strip() != source:
            raise ValueError(f"{platform} 产物源码回执不一致。")
        streaming = candidate / "StreamingAssets"
        verify_platform(streaming, platform)
        manifest = json.loads((streaming / platform / "BuildManifest.json").read_text(encoding="utf-8-sig"))
        if manifest.get(INPUT_FIELD) != expected_input:
            raise ValueError(f"{platform} 的 GameRes 版本与当前提交不一致。")
    shared = candidates["PC"]
    text_outputs = {relative: canonical_text(checked_file(shared, shared / relative).read_bytes())
                    for relative in GENERATED if relative != PACKED_MAP}
    for candidate in candidates.values():
        for relative, expected in text_outputs.items():
            if canonical_text(checked_file(candidate, candidate / relative).read_bytes()) != expected:
                raise ValueError(f"三端公共资源映射或路径常量不一致：{relative}")
        verify_packed_map(checked_file(candidate, candidate / PACKED_MAP), text_outputs[READABLE_MAP])

    # 发布只在 Actions 专用检出执行。整端换包同时清除已废弃的旧包。
    assets = repo / ASSETS
    streaming = assets / "StreamingAssets"
    if streaming.resolve() != streaming:
        raise ValueError("StreamingAssets 必须是本轮检出的真实路径。")
    destinations = [streaming / name for platform in TARGETS for name in (platform, platform + ".meta")]
    destinations.extend(assets / relative for relative in GENERATED)
    if any(path.resolve() != path for path in destinations):
        raise ValueError("拒绝覆盖发布检出里的链接路径。")
    streaming.mkdir(exist_ok=True)
    for platform, candidate in candidates.items():
        target = streaming / platform
        if target.exists():
            shutil.rmtree(target)
        shutil.copytree(candidate / "StreamingAssets" / platform, target)
        shutil.copyfile(candidate / "StreamingAssets" / f"{platform}.meta", streaming / f"{platform}.meta")
    for relative in GENERATED:
        shutil.copyfile(shared / relative, assets / relative)
    paths = [ASSETS / "StreamingAssets" / name for platform in TARGETS for name in (platform, platform + ".meta")]
    paths.extend(ASSETS / relative for relative in GENERATED)
    git(repo, "add", "-A", "--", *(path.as_posix() for path in paths))
    print(f"三端资源使用同一提交 {source}，公共资源映射一致。")


def main():
    """给 Actions 提供检测、准备、收集和安装入口，只有专用检出可修改文件。"""
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="operation", required=True)
    scan_parser = commands.add_parser("scan")
    scan_parser.add_argument("--force", action="store_true", help="手动验收时构建完整三端产物")
    prepare_parser = commands.add_parser("prepare")
    prepare_parser.add_argument("platform", choices=TARGETS)
    stage_parser = commands.add_parser("stage")
    stage_parser.add_argument("platform", choices=TARGETS)
    stage_parser.add_argument("candidate", type=Path)
    install_parser = commands.add_parser("install")
    install_parser.add_argument("artifacts", type=Path)
    install_parser.add_argument("source")
    args = parser.parse_args()
    repo = release.REPO
    if args.operation == "scan":
        source = git(repo, "rev-parse", "HEAD").decode().strip()
        missing = list(TARGETS) if args.force else missing_platforms(repo)
        print(f"main {source} 待补建平台 {'、'.join(missing) if missing else '无'}。")
        with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
            output.write(f"source={source}\nneeded={str(bool(missing)).lower()}\nmissing={','.join(missing)}\n")
        return
    gameci_release.require_checkout()
    if args.operation == "prepare":
        prepare(args.platform)
    elif args.operation == "stage":
        stage(repo, args.platform, args.candidate)
    else:
        install(repo, args.artifacts, args.source)


if __name__ == "__main__":
    main()
