"""验收本机发布的 AB，并用同一资源版本补齐主分支缺少的平台。"""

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
import tempfile

import gameci_release
import release


# 复用正式出包的 Unity BuildTarget 与 StreamingAssets 目录名。
TARGETS = {platform: target for _, target, platform in gameci_release.GAMECI_TARGETS.values()}
# 源纹理、分包标记和材质使用的 Shader 必须属于同一资源版本。
ASSETS = release.PROJECT.relative_to(release.REPO) / "Assets"
RESOURCE_INPUTS = tuple((ASSETS / name).as_posix() for name in ("GameRes", "GameRes.meta", "GameShader", "GameShader.meta"))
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
# 本机和云端使用同一个清单字段，历史清单允许没有此字段。
INPUT_FIELD = "revGameResourceInput"
# 将平台包绑定到构建时的公共映射和路径常量，防止仅提交平台目录后误复用。
GENERATED_FIELD = "revGameGeneratedSha256"
# 两个不同的 GitHub 任务用这份回执认领同一源码提交。
SOURCE_FILE = "source.txt"


def git(repo, *args):
    """读取 Git 的原始字节，路径由调用方使用正斜杠表达。"""
    return subprocess.check_output(["git", "-C", str(repo), *args])


def resource_input(repo, revision="HEAD"):
    """按 Git 树计算资源指纹，开发者可传暂存树，云端默认用已检出的提交。"""
    tree = git(repo, "ls-tree", "-z", revision, "--", *RESOURCE_INPUTS)
    if not any(row.startswith(b"040000 tree ") for row in tree.split(b"\0")):
        raise ValueError("当前提交缺少 Assets/GameRes 目录。")
    return hashlib.sha256(tree).hexdigest()


def staged_resource_input(repo):
    """构建前后都要求 Unity 使用的资源内容已暂存，避免把未入库素材混入成品。"""
    if (git(repo, "diff", "--name-only", "-z", "--", *RESOURCE_INPUTS)
            or git(repo, "ls-files", "--others", "--exclude-standard", "-z", "--", *RESOURCE_INPUTS)):
        raise ValueError("GameRes 或 GameShader 有未暂存内容，请核对并暂存本轮确实用于构建的素材。")
    tree = git(repo, "write-tree").decode().strip()
    return resource_input(repo, tree)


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


def previous_resource_revision(repo):
    """找最近一次资源修改的父提交，供没有资源指纹的历史清单核对。"""
    latest = git(repo, "log", "-1", "--first-parent", "--format=%H", "HEAD", "--", *RESOURCE_INPUTS).decode().strip()
    if not latest:
        raise ValueError("找不到 GameRes 或 GameShader 的提交，请为检测任务检出完整历史。")
    first_parent = git(repo, "show", "-s", "--format=%P", latest).decode().split()
    return first_parent[0] if first_parent else None


def verify_current_platform(repo, streaming, platform, expected_input, before):
    """同时校验发布文件、配对标记及资源版本，供扫描和云端复用前使用。"""
    verify_platform(streaming, platform)
    manifest = json.loads((streaming / platform / "BuildManifest.json").read_text(encoding="utf-8-sig"))
    if INPUT_FIELD in manifest:
        if manifest[INPUT_FIELD] != expected_input:
            raise ValueError("构建清单记录的资源版本已落后。")
        # 旧版资源指纹只覆盖源素材，首次升级需重新生成可核对的清单。
        if manifest.get(GENERATED_FIELD) != generated_digest(streaming.parent):
            raise ValueError("平台清单缺少公共文件摘要或与已提交的映射、路径常量不符。")
    elif before and payload_tree(repo, before, platform) == payload_tree(repo, "HEAD", platform):
        # 兼容旧清单时看实际包内容，单独补交清单和 .meta 不视为更新。
        raise ValueError("自最近一次资源变更以来没有更新实际包文件。")


def check_player(repo, target):
    """打包前核对所选平台的资源指纹和公共文件，禁止混用新代码与未回写的旧 AB。"""
    platform = gameci_release.GAMECI_TARGETS[target][2]
    streaming = repo / ASSETS / "StreamingAssets"
    manifest = json.loads((streaming / platform / "BuildManifest.json").read_text(encoding="utf-8-sig"))
    if INPUT_FIELD not in manifest:
        raise ValueError(f"{platform} 清单无资源指纹，需先在自动补包工作流完整构建并回写。")
    try:
        verify_current_platform(repo, streaming, platform, resource_input(repo), None)
    except ValueError as error:
        raise ValueError(f"{platform} 未通过同版检查：{error} 请从同版 AB 已回写的提交启动出包。") from error
    print(f"{platform} 已核对源码、公共文件、包摘要及配对 .meta。")


def missing_platforms(repo):
    """逐端判断当前 main 仍缺哪些同版资源包。"""
    before = previous_resource_revision(repo)
    expected_resource = resource_input(repo)
    streaming = repo / ASSETS / "StreamingAssets"
    missing = []
    for platform in TARGETS:
        try:
            verify_current_platform(repo, streaming, platform, expected_resource, before)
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
        raise ValueError("构建期间资源源文件或导入标记发生变化，请先提交资源制作结果。")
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
    manifest[GENERATED_FIELD] = generated_digest(assets)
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


def generated_digest(assets):
    """先核对压缩映射，再按固定顺序汇总规范正文摘要，忽略跨系统换行和 gzip 头差异。"""
    digest = hashlib.sha256()
    for relative in GENERATED:
        if relative == PACKED_MAP:
            continue
        text = canonical_text(checked_file(assets, assets / relative).read_bytes())
        if relative == READABLE_MAP:
            verify_packed_map(checked_file(assets, assets / PACKED_MAP), text)
        digest.update(hashlib.sha256(text).digest())
    return digest.hexdigest()


def stamp_local(repo, platform, expected_input):
    """确认本机发布与编译前暂存的资源指纹一致，再原子写入发布清单供云端复用。"""
    if staged_resource_input(repo) != expected_input:
        raise ValueError("本机 AB 构建前后的暂存资源版本不同，请重新构建。")
    assets = repo / ASSETS
    streaming = assets / "StreamingAssets"
    published = checked_file(streaming, streaming / platform / "BuildManifest.json")
    built = checked_file(assets.parent, assets.parent / "AssetBundles" / platform / "BuildManifest.json")
    manifest = json.loads(published.read_text(encoding="utf-8-sig"))
    already_stamped = manifest.pop(INPUT_FIELD, None)
    previous_digest = manifest.pop(GENERATED_FIELD, None)
    if already_stamped not in (None, expected_input) or manifest != json.loads(built.read_text(encoding="utf-8-sig")):
        raise ValueError(f"{platform} 尚未通过 RevAB 发布本轮构建。")
    files = verify_platform(streaming, platform)
    current_digest = generated_digest(assets)
    if previous_digest not in (None, current_digest):
        raise ValueError(f"{platform} 盖章后公共文件已变化，请重新构建。")

    # 在忽略的 AssetBundles 下完成写入，再在同一工程盘替换正式清单，避免中断留下半份 JSON。
    if already_stamped is None or previous_digest is None:
        with tempfile.TemporaryDirectory(dir=built.parent) as scratch:
            replacement = Path(scratch) / published.name
            manifest[INPUT_FIELD] = expected_input
            manifest[GENERATED_FIELD] = current_digest
            replacement.write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n",
                                   encoding="utf-8", newline="\n")
            replacement.replace(published)
    print(f"{platform} 已核对本机 {len(files)} 份清单文件及配对 .meta，资源版本 {expected_input}。")


def install(repo, artifacts, source, platforms=None):
    """兼容单份候选直接解包的布局，验齐版本和公共映射后仅替换计划补建的平台。"""
    if git(repo, "rev-parse", "HEAD").decode().strip() != source:
        raise ValueError("产物源码与本轮发布检出不一致。")
    planned = list(TARGETS if platforms is None else platforms)
    if not planned or len(set(planned)) != len(planned) or set(planned) - TARGETS.keys():
        raise ValueError("本轮云端构建的平台列表无效。")
    expected_input = resource_input(repo)
    assets = repo / ASSETS
    streaming = assets / "StreamingAssets"
    candidates = {platform: artifacts / f"RevGame-AB-{platform}-{source}" for platform in planned}
    # download-artifact 只匹配到一份产物时会直接解到下载根目录，多份则各用自己的目录。
    # 仅在计划也只有一个平台且具名目录缺失时读取根目录，后续仍核对源码、目标和全部包摘要。
    if len(planned) == 1:
        platform = planned[0]
        if not candidates[platform].exists() and (artifacts / SOURCE_FILE).is_file():
            candidates[platform] = artifacts
    # 先保留各端构建时的摘要，等正文和压缩包通过逐项核对后再比对。
    candidate_digests = {}
    for platform, candidate in candidates.items():
        if checked_file(artifacts, candidate / SOURCE_FILE).read_text(encoding="utf-8").strip() != source:
            raise ValueError(f"{platform} 产物源码回执不一致。")
        candidate_streaming = candidate / "StreamingAssets"
        verify_platform(candidate_streaming, platform)
        manifest = json.loads((candidate_streaming / platform / "BuildManifest.json").read_text(encoding="utf-8-sig"))
        if manifest.get(INPUT_FIELD) != expected_input:
            raise ValueError(f"{platform} 的资源版本与当前提交不一致。")
        candidate_digests[platform] = manifest.get(GENERATED_FIELD)

    reused = [platform for platform in TARGETS if platform not in candidates]
    if reused:
        before = previous_resource_revision(repo)
        for platform in reused:
            verify_current_platform(repo, streaming, platform, expected_input, before)
    # 部分构建以已入库的公共映射为准，确认候选语义相同后即可原样保留本机生成的文件。
    shared = assets if reused else next(iter(candidates.values()))
    text_outputs = {relative: canonical_text(checked_file(shared, shared / relative).read_bytes())
                    for relative in GENERATED if relative != PACKED_MAP}
    expected_digest = generated_digest(shared)
    for platform, candidate in candidates.items():
        for relative, expected in text_outputs.items():
            if canonical_text(checked_file(candidate, candidate / relative).read_bytes()) != expected:
                raise ValueError(f"三端公共资源映射或路径常量不一致：{relative}")
        verify_packed_map(checked_file(candidate, candidate / PACKED_MAP), text_outputs[READABLE_MAP])
        if candidate_digests[platform] != expected_digest:
            raise ValueError(f"{platform} 候选清单与公共文件摘要不一致。")

    # 发布只在 Actions 专用检出执行。整端换包同时清除已废弃的旧包。
    if streaming.resolve() != streaming:
        raise ValueError("StreamingAssets 必须是本轮检出的真实路径。")
    destinations = [streaming / name for platform in planned for name in (platform, platform + ".meta")]
    if not reused:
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
    if not reused:
        for relative in GENERATED:
            shutil.copyfile(shared / relative, assets / relative)
    git(repo, "add", "-A", "--", *(path.relative_to(repo).as_posix() for path in destinations))
    print(f"三端资源与提交 {source} 的版本一致，"
          f"云端补建 {'、'.join(planned)}，复用 {'、'.join(reused) or '无'}，公共资源映射一致。")


def main():
    """按本机暂存树验包，或在 Actions 专用检出中检测、收集和安装。"""
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="operation", required=True)
    commands.add_parser("local-input", help="读取本机已暂存的资源指纹，须在构建前保存")
    stamp_parser = commands.add_parser("stamp-local", help="校验本机已发布的平台 AB 和资源指纹")
    stamp_parser.add_argument("platform", choices=TARGETS)
    stamp_parser.add_argument("expected_input", help="开始构建前由 local-input 读取的指纹")
    scan_parser = commands.add_parser("scan")
    player_parser = commands.add_parser("check-player", help="核对实际出包提交的资源版本")
    player_parser.add_argument("target", choices=gameci_release.GAMECI_TARGETS)
    scan_parser.add_argument("--force", action="store_true", help="手动验收时构建完整三端产物")
    prepare_parser = commands.add_parser("prepare")
    prepare_parser.add_argument("platform", choices=TARGETS)
    stage_parser = commands.add_parser("stage")
    stage_parser.add_argument("platform", choices=TARGETS)
    stage_parser.add_argument("candidate", type=Path)
    install_parser = commands.add_parser("install")
    install_parser.add_argument("artifacts", type=Path)
    install_parser.add_argument("source")
    install_parser.add_argument("--platforms", nargs="+", choices=TARGETS)
    args = parser.parse_args()
    repo = release.REPO
    if args.operation == "local-input":
        print(staged_resource_input(repo))
        return
    if args.operation == "stamp-local":
        stamp_local(repo, args.platform, args.expected_input)
        return
    if args.operation == "check-player":
        check_player(repo, args.target)
        return
    if args.operation == "scan":
        source = git(repo, "rev-parse", "HEAD").decode().strip()
        missing = list(TARGETS) if args.force else missing_platforms(repo)
        print(f"main {source} 待补建平台 {'、'.join(missing) if missing else '无'}。")
        with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
            output.write(f"source={source}\nneeded={str(bool(missing)).lower()}\n"
                         f"missing={','.join(missing)}\nplatforms={json.dumps(missing)}\n")
        return
    gameci_release.require_checkout()
    if args.operation == "prepare":
        prepare(args.platform)
    elif args.operation == "stage":
        stage(repo, args.platform, args.candidate)
    else:
        install(repo, args.artifacts, args.source, args.platforms)


if __name__ == "__main__":
    main()
