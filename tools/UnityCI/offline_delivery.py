"""只在选择离线压缩的 Android GameCI 临时检出中切换交付副本。"""

import lzma
import shutil
import sys

import release


# 调用本仓库已经同步的 RevCLI 离线封装工具，无需安装任何 pip 依赖。
sys.path.insert(0, str(release.PROJECT.parent / "Revolution.RevCLI"))
from revautomation import offline_bundle


def stage(streaming, stash, original):
    """先在 Assets 外生成完整副本。只有全部内容相等且摘要可验证时才交换目录。"""
    selected = streaming / "Android"
    work = stash / "offline"
    saved = work / "original" / "Android"
    candidate = work / "candidate" / "Android"
    saved.parent.mkdir(parents=True, exist_ok=False)
    try:
        offline_bundle.prepare(selected, candidate, keep=["ui_loading"])
        delivery = release.bundle_inventory(candidate.parent, "Android", "Android")
    except (ValueError, OSError, RuntimeError, lzma.LZMAError) as error:
        # 不支持的版本、空间不足或压缩没有收益均沿用已验证的原包；绝不发布半份候选。
        if release.bundle_inventory(streaming, "Android", "Android") != original:
            raise ValueError("离线封装期间源 AB 已改变") from error
        print(f"::warning::离线候选未启用，继续使用原始 Android AB：{error}")
        return None
    selected.rename(saved)
    candidate.rename(selected)
    return delivery


def verify(streaming, stash, receipt):
    """APK 验包前复验原包及压缩容器。原清单、展开内容和实际 APK 分别验证。"""
    source = stash / "offline" / "original"
    if release.bundle_inventory(source, "Android", "Android") != receipt["sourceFiles"]:
        raise ValueError("暂存的 Android 源 AB 与首次校验不符")
    saved = offline_bundle.verify(source / "Android", streaming / "Android")
    print(f"已逐包还原核对全部 Android 内容，离线包节省 {saved:,} 字节。")
    return saved


def restore(streaming, stash):
    """支持两次改名之间中断。先把源目录完整归位，再删除仅由本轮生成的副本。"""
    work = stash / "offline"
    if not work.is_dir() or work.resolve().parent != stash or release.is_link(work):
        raise ValueError("离线包临时目录异常")
    saved = work / "original" / "Android"
    selected = streaming / "Android"
    if saved.is_dir():
        if saved.resolve() != saved or release.is_link(saved):
            raise ValueError("暂存 Android 源目录异常")
        if selected.exists():
            if selected.resolve() != selected or release.is_link(selected):
                raise ValueError("当前 Android 目录异常")
            selected.rename(work / "returned")
        saved.rename(selected)
    shutil.rmtree(work)
