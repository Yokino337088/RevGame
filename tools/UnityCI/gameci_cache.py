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
    prefix = f"revgame-import-v3-{context}-{import_compatibility(repo)}-"
    assets = git_output(repo, "rev-parse", f"HEAD:{PROJECT}/Assets").decode("ascii").strip()
    # Player 与预热会注入同一个编辑器脚本，精确键跟随该脚本的版本。
    entry = "ab"
    if purpose == "player":
        entry = git_output(repo, "rev-parse", "HEAD:tools/UnityCI/RevGameGameCiRelease.cs").decode("ascii").strip()
    # 旧缓存只在完整旧配置指纹匹配时回退，本轮成功后写入新键。
    legacy = f"revgame-import-v2-{context}-{legacy_compatibility}-" if legacy_compatibility else ""
    return {"key": f"{prefix}{assets}-{entry}", "prefix": prefix, "legacy-prefix": legacy}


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
    with Path(os.environ["GITHUB_OUTPUT"]).open("a", encoding="utf-8") as output:
        for name, value in keys.items():
            print(f"{name}={value}", file=output)


if __name__ == "__main__":
    main()
