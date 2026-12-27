"""为 RevGame 的 Player、导入预热和 AB 构建计算同一套导入缓存身份。"""

import argparse
import hashlib
import os
import re
import subprocess
from pathlib import Path

import release


# 使用仓库相对路径定位 Unity 项目，Git 在 Windows 和 Linux 上都用正斜线。
PROJECT = release.PROJECT.relative_to(release.REPO).as_posix()
# ProMotion 只影响 Apple Player，当前三端的导入兼容键忽略这一行。
PLAYER_SETTINGS = f"{PROJECT}/ProjectSettings/ProjectSettings.asset"
# 566c45e0 的 v2 缓存与当前规范化配置只差 ProMotion，供仍留有旧缓存的平台迁移。
PRE_PROMOTION_V2 = {
    "abb925bfa048d7b9fc379cad37aaa4ac4ca73525b348a0465d39751fa82ee748":
        "54b0c59e53692bd61a43d4a44f80729f30787b1520da9c4c02323ffe2a1a5779",
}


def git_output(repo, *arguments):
    """读取指定检出的 Git 对象，保留原始字节并在对象缺失时退出。"""
    return subprocess.check_output(["git", *arguments], cwd=repo)


def import_compatibility(repo):
    """从 HEAD 计算三端导入配置指纹，排除未提交文件和 Apple ProMotion。"""
    inputs = git_output(repo, "ls-tree", "-rz", "HEAD", "--",
                        f"{PROJECT}/Packages", f"{PROJECT}/ProjectSettings")
    digest = hashlib.sha256()
    for entry in inputs.rstrip(b"\0").split(b"\0"):
        metadata, path = entry.split(b"\t", 1)
        if path == PLAYER_SETTINGS.encode("utf-8"):
            mode, kind, object_id = metadata.split()
            settings = git_output(repo, "cat-file", "blob", object_id.decode("ascii"))
            settings = re.sub(rb"(?m)^  appleEnableProMotion:[^\r\n]*(?:\r?\n|\Z)", b"", settings)
            metadata = b" ".join((mode, kind, hashlib.sha256(settings).hexdigest().encode("ascii")))
        digest.update(metadata + b"\t" + path + b"\0")
    return digest.hexdigest()


def v3_assets(repo, android):
    """原样保留 v3 的树指纹，供临时切回旧写入格式时使用。"""
    assets = git_output(repo, "rev-parse", f"HEAD:{PROJECT}/Assets").decode("ascii").strip()
    if android:
        # 仅排除平台发布目录。保留公共 StreamingAssets、导入设置和全部源资产。
        roots = git_output(repo, "ls-tree", "-z", f"HEAD:{PROJECT}/Assets")
        stream = b"StreamingAssets"
        entries = [item for item in roots.split(b"\0") if item]
        if any(item.endswith(b"\t" + stream) for item in entries):
            shared = git_output(repo, "ls-tree", "-z", f"HEAD:{PROJECT}/Assets/StreamingAssets")
            entries = [item for item in entries if not item.endswith(b"\t" + stream)]
            for item in shared.split(b"\0"):
                if item and item.split(b"\t", 1)[1].removesuffix(b".meta") not in (b"PC", b"Android", b"WebGL"):
                    entries.append(stream + b"/" + item)
            assets = hashlib.sha256(b"\0".join(entries)).hexdigest()[:40]
    return assets


# 生成代码和导入工具的依赖继续按内容计算，补充例外时使用 GameScripts 下的相对路径。
IMPORT_DEPENDENCIES = (b"Generated/",)


def import_fingerprint(repo, android):
    """从 Git 对象读取完整输入，稀疏预热和正式检出使用相同的第一层身份。"""
    digest = hashlib.sha256()
    tree = git_output(repo, "ls-tree", "-rz", f"HEAD:{PROJECT}/Assets")
    for row in tree.split(b"\0"):
        if not row:
            continue
        metadata, path = row.split(b"\t", 1)
        # Android 交付时会替换三端成品目录，公共文件仍然参与导入。
        if android and path.startswith(b"StreamingAssets/"):
            if path.split(b"/", 2)[1].removesuffix(b".meta") in (b"PC", b"Android", b"WebGL"):
                continue
        if path.startswith(b"GameScripts/") and path.endswith(b".cs"):
            relative = path.removeprefix(b"GameScripts/")
            folders = relative.lower().split(b"/")[:-1]
            if (metadata.startswith(b"100") and not relative.startswith(IMPORT_DEPENDENCIES)
                    and not {b"editor", b"plugins", b"analyzers"}.intersection(folders)):
                # 仅忽略普通脚本的 blob 摘要。保留模式、类型和路径，独立的 .meta 仍取完整记录。
                metadata = metadata.rsplit(b" ", 1)[0]
        digest.update(metadata + b"\t" + path + b"\0")
    return digest.hexdigest()


def import_cache_keys(repo, platform, image, runner_os, runner_arch, purpose, legacy_compatibility,
                      epoch="", version="v4"):
    """默认写 v4，兼容旧缓存。手动换代时仅在指定代次中恢复，避免重新取回问题归档。"""
    context = f"{runner_os}-{runner_arch}-{platform}-{image.rsplit('@sha256:', 1)[-1]}"
    # 离线封装只改变交付目录。旧离线缓存仍可供 Android Player 迁移。
    android = platform == "android"
    offline_context = context if android and image.endswith("-offline-v1") else ""
    if android:
        context = context.removesuffix("-offline-v1")
    compatibility = import_compatibility(repo)
    v3 = f"revgame-import-v3-{context}-{compatibility}-"
    if version == "v3":
        prefix = v3
        assets = v3_assets(repo, android)
    else:
        # 对变量取定长摘要，保证换行、分隔符等内容不会进入 Actions 输出及缓存键。
        generation = hashlib.sha256(epoch.encode("utf-8")).hexdigest()[:16]
        prefix = f"revgame-import-v4-{context}-{compatibility}-{generation}-"
        assets = import_fingerprint(repo, android)
    # Player 与预热会注入同一个编辑器脚本，精确键跟随该脚本的版本。
    entry = "ab"
    if purpose == "player":
        entry = git_output(repo, "rev-parse", "HEAD:tools/UnityCI/RevGameGameCiRelease.cs").decode("ascii").strip()
    # 旧缓存只在完整旧配置指纹匹配时回退，本轮成功后写入新键。
    legacy = f"revgame-import-v2-{context}-{legacy_compatibility}-" if legacy_compatibility else ""
    # 已确认只有 ProMotion 不同的一批旧缓存也可回退，其他配置变化时不启用这一前缀。
    previous = PRE_PROMOTION_V2.get(compatibility)
    migration = f"revgame-import-v2-{context}-{previous}-" if previous and previous != legacy_compatibility else ""
    # 默认代次先尝试同代 v4，再按环境匹配旧离线、普通 v3 和历史 v2 缓存。
    migrate = version == "v3" or not epoch
    offline = f"revgame-import-v3-{offline_context}-{compatibility}-" if offline_context else ""
    return {"key": f"{prefix}{assets}-{entry}", "prefix": prefix,
            "same-assets": f"{prefix}{assets}-" if android else "",
            "v3-prefix": v3 if migrate and version != "v3" else "",
            "offline-prefix": offline if migrate else "",
            "legacy-prefix": legacy if migrate else "", "migration-prefix": migration if migrate else ""}


# 影响编译的源文件、引用、分析器、程序集边界和编译响应文件。元数据决定插件导入平台。
MANAGED = (b".cs", b".asmdef", b".asmref", b".rsp", b".dll", b".winmd", b".analyzerconfig",
           b".editorconfig", b".ruleset", b".additionalfile", b".inputactions")
# 原生插件、链接器、WebGL 桥接和平台构建模板也会使 Player 的编译对象失效。
NATIVE = (b".c", b".cc", b".cpp", b".cxx", b".m", b".mm", b".h", b".hpp", b".so", b".a",
          b".lib", b".aar", b".jar", b".java", b".kt", b".jslib", b".jspre", b".gradle", b".wasm")


def compile_keys(repo, platform, image, runner_os, runner_arch, flavor, epoch="", offline=False):
    """从提交对象计算候选键。程序集只精确恢复，Bee 仍需自行验证节点的实际输入。"""
    if flavor not in ("import", "official", "test"):
        raise ValueError("未知的 GameCI 编译配置")
    # 用完整设置树隔离编译环境，不沿用资源导入层的历史兼容例外。
    # 临时 AOT 脚本不会提交，生成器必须进入编译环境指纹，避免代码生成规则变化后复用旧 DLL。
    generated = [] if platform == "webgl" else ["tools/Revolution.PatchCompiler", "tools/UnityCI/revpatch.py"]
    settings = git_output(repo, "ls-tree", "-z", "HEAD", "--", f"{PROJECT}/Packages",
                          f"{PROJECT}/ProjectSettings", "tools/UnityCI/RevGameGameCiRelease.cs",
                          "tools/UnityCI/gameci_release.py", f"{PROJECT}/csc.rsp", *generated)
    context = "\0".join((runner_os, runner_arch, platform, image, epoch)).encode()
    environment = hashlib.sha256(context + b"\0" + settings).hexdigest()
    managed, native = hashlib.sha256(), hashlib.sha256()
    tree = git_output(repo, "ls-tree", "-rz", "HEAD", "--", f"{PROJECT}/Assets")
    for record in tree.split(b"\0"):
        if not record:
            continue
        path = record.split(b"\t", 1)[1].lower().removesuffix(b".meta")
        if b"/streamingassets/" in path:
            continue
        if path.endswith(MANAGED) or b"/analyzers/" in path or b"/plugins/" in path:
            managed.update(record + b"\0")
        if path.endswith(NATIVE) or path.endswith(b"/link.xml") or b"/webgltemplates/" in path:
            native.update(record + b"\0")
    code = managed.hexdigest()
    # Editor 的程序集只由预热写入。测试宏只在 BuildPlayer 时添加，Player 的 Bee 状态按包型分离。
    base = f"revgame-bee-v3-{platform}-{environment}-"
    # 离线封装只替换 StreamingAssets。可读相同的预热 DLL，不能写入普通 Player 的 Bee 键。
    variant = flavor + ("-lzma" if offline else "-standard")
    prefix = f"{base}{variant}-"
    suffix = f"{code}-{native.hexdigest()}"
    return {"scripts": f"revgame-editor-v1-{platform}-{environment}-{code}",
            "bee": prefix + suffix, "bee-prefix": prefix,
            "seed": base + "import-standard-" + suffix if flavor != "import" else "",
            "machine": f"revgame-machine-v1-{platform}-{variant}-{environment}-{native.hexdigest()}"}


def main():
    """把两类构建共用的缓存键写入当前 Actions 步骤输出。"""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("purpose", choices=("player", "ab"))
    args = parser.parse_args()
    keys = import_cache_keys(
        release.REPO, os.environ["REVGAME_CACHE_PLATFORM"], os.environ["REVGAME_CACHE_IMAGE"],
        os.environ["RUNNER_OS"], os.environ["RUNNER_ARCH"], args.purpose,
        os.environ.get("REVGAME_LEGACY_IMPORT_COMPATIBILITY", ""),
        epoch=os.environ.get("REVGAME_IMPORT_CACHE_EPOCH", "").strip(),
        version=os.environ.get("REVGAME_IMPORT_CACHE_VERSION", "").strip().lower() or "v4",
    )
    if args.purpose == "player" and os.environ.get("REVGAME_DISABLE_COMPILE_CACHE", "").lower() != "true":
        image = os.environ["REVGAME_CACHE_IMAGE"]
        keys.update(compile_keys(release.REPO, os.environ["REVGAME_CACHE_PLATFORM"],
                                 image.removesuffix("-offline-v1"), os.environ["RUNNER_OS"],
                                 os.environ["RUNNER_ARCH"], os.environ["REVGAME_FLAVOR"],
                                 os.environ.get("REVGAME_CACHE_EPOCH", ""), image.endswith("-offline-v1")))
        # Android 和 Windows 使用工作区专用目录，WebGL 保留容器用户目录。
        keys["machine-path"] = ("Library/bee_cache" if os.environ["REVGAME_CACHE_PLATFORM"] in ("windows", "android") else
                                str(Path(os.environ["RUNNER_TEMP"]) / "_github_home/.cache/unity3d/bee"))
    with Path(os.environ["GITHUB_OUTPUT"]).open("a", encoding="utf-8") as output:
        for name, value in keys.items():
            print(f"{name}={value}", file=output)


if __name__ == "__main__":
    main()
