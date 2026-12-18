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


def import_cache_keys(repo, platform, image, runner_os, runner_arch, purpose, legacy_compatibility):
    """返回精确键、兼容前缀和迁移期旧键，隔离平台和编辑器镜像。"""
    context = f"{runner_os}-{runner_arch}-{platform}-{image.rsplit('@sha256:', 1)[-1]}"
    compatibility = import_compatibility(repo)
    prefix = f"revgame-import-v3-{context}-{compatibility}-"
    assets = git_output(repo, "rev-parse", f"HEAD:{PROJECT}/Assets").decode("ascii").strip()
    # Player 与预热会注入同一个编辑器脚本，精确键跟随该脚本的版本。
    entry = "ab"
    if purpose == "player":
        entry = git_output(repo, "rev-parse", "HEAD:tools/UnityCI/RevGameGameCiRelease.cs").decode("ascii").strip()
    # 旧缓存只在完整旧配置指纹匹配时回退，本轮成功后写入新键。
    legacy = f"revgame-import-v2-{context}-{legacy_compatibility}-" if legacy_compatibility else ""
    # 已确认只有 ProMotion 不同的一批旧缓存也可回退，其他配置变化时不启用这一前缀。
    previous = PRE_PROMOTION_V2.get(compatibility)
    migration = f"revgame-import-v2-{context}-{previous}-" if previous and previous != legacy_compatibility else ""
    # 离线封装只替换 StreamingAssets。仅借用同镜像、同项目配置的导入数据库，
    # 让 Unity 增量核对变更，写回仍用独立离线键，不污染普通包和 AB 预热。
    standard = ""
    if purpose == "player" and platform == "android" and image.endswith("-offline-v1"):
        standard = f"revgame-import-v3-{context.removesuffix('-offline-v1')}-{compatibility}-"
    return {"key": f"{prefix}{assets}-{entry}", "prefix": prefix,
            "standard-assets": f"{standard}{assets}-" if standard else "", "standard-prefix": standard,
            "legacy-prefix": legacy, "migration-prefix": migration}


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
    settings = git_output(repo, "ls-tree", "-z", "HEAD", "--", f"{PROJECT}/Packages",
                          f"{PROJECT}/ProjectSettings", "tools/UnityCI/RevGameGameCiRelease.cs",
                          "tools/UnityCI/gameci_release.py", f"{PROJECT}/csc.rsp")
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
    )
    if args.purpose == "player" and os.environ.get("REVGAME_DISABLE_COMPILE_CACHE", "").lower() != "true":
        image = os.environ["REVGAME_CACHE_IMAGE"]
        keys.update(compile_keys(release.REPO, os.environ["REVGAME_CACHE_PLATFORM"],
                                 image.removesuffix("-offline-v1"), os.environ["RUNNER_OS"],
                                 os.environ["RUNNER_ARCH"], os.environ["REVGAME_FLAVOR"],
                                 os.environ.get("REVGAME_CACHE_EPOCH", ""), image.endswith("-offline-v1")))
        # 固定版 GameCI 把 Windows 机器缓存指向工作区；Linux 把 Runner 临时家目录挂到 /root。
        keys["machine-path"] = ("Library/bee_cache" if os.environ["RUNNER_OS"] == "Windows" else
                                str(Path(os.environ["RUNNER_TEMP"]) / "_github_home/.cache/unity3d/bee"))
    with Path(os.environ["GITHUB_OUTPUT"]).open("a", encoding="utf-8") as output:
        for name, value in keys.items():
            print(f"{name}={value}", file=output)


if __name__ == "__main__":
    main()
