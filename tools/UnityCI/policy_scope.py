"""按离线工程编译输入选择回归，输出 GitHub Actions 的步骤变量。"""

import os
import posixpath
import subprocess
import xml.etree.ElementTree as ET


# 与工作流输出一一对应，测试工程本身也是输入。
PROJECTS = {
    "combat": "RevGame_Client/Tests/CombatAttackRegression/CombatAttackRegression.csproj",
    "go": "tools/PvpRulesChecks/PvpRulesChecks.csproj",
    "duel": "tools/DuelPredictionChecks/DuelPredictionChecks.csproj",
    "service": "tools/PvpServiceChecks/PvpServiceChecks.csproj",
}


def inputs(project):
    """从提交对象读取项目文件，稀疏检出也能解析共享源码、排除项和原生库。"""
    xml = subprocess.check_output(["git", "show", f"HEAD:{project}"])
    root = ET.fromstring(xml)
    assets = root.findtext("PropertyGroup/GameAssets", "")
    yield project
    # SDK 默认扫描项目内源码，决斗预测工程依赖该行为。
    if root.findtext("PropertyGroup/EnableDefaultCompileItems") != "false":
        yield f":(glob){posixpath.dirname(project)}/**/*.cs"
    for item in root.findall("ItemGroup/*"):
        for key, prefix in (("Include", ":(glob)"), ("Exclude", ":(glob,exclude)")):
            for pattern in item.get(key, "").split(";"):
                if pattern:
                    relative = pattern.replace("$(GameAssets)", assets).replace("\\", "/")
                    yield prefix + posixpath.normpath(posixpath.join(posixpath.dirname(project), relative))

    # 远征控制台还会直接从磁盘读取导表文本。
    if project == PROJECTS["combat"]:
        for table in ("PieceConfig", "StarConfig", "PrepBuffConfig", "BattleEventConfig",
                      "EventRotationConfig", "ChapterConfig", "EnemyRosterConfig", "EnemyReinforceConfig",
                      "RewardConfig", "RewardBoostConfig", "BossSkillConfig", "BalanceRule"):
            yield f"RevGame_Client/UnityProject/RevGame.Unity/Assets/GameRes/Data/{table}.txt"


def changed(base, paths):
    """关闭重命名合并，让移出某个模块的文件也触发原模块检查。"""
    result = subprocess.run(["git", "diff", "--quiet", "--no-renames", base, "HEAD", "--", *paths])
    if result.returncode != 1:
        result.check_returncode()
    return result.returncode == 1


def delivery_inputs():
    """只对 main 推送分发构建工作流。原生库输入与 native_windows.py 共用一份定义。"""
    import native_windows
    from release_asset_bundles import ASSETS, GENERATED, RESOURCE_INPUTS

    yield "native", [*native_windows.INPUTS, *native_windows.PRODUCTS, native_windows.RECEIPT,
                     "tools/UnityCI/native_windows.py"]
    # 成品、共享映射或下载分组改变时也须核验，不能只看源图。
    yield "assets", [*RESOURCE_INPUTS, (ASSETS / "StreamingAssets").as_posix(),
                     *((ASSETS / name).as_posix() for name in GENERATED),
                     "tools/UnityCI/resource_groups.py", "tools/UnityCI/resource_ownership.json",
                     "tools/UnityCI/asset_public_key.txt", "tools/UnityCI/release_asset_bundles.py",
                     "tools/UnityCI/release.py"]
    # 导入预热读取 Unity 工程和实际参与导入的工具，忽略普通 CI 配置与文档。
    yield "warm", [ASSETS.parent.as_posix(), ".gitattributes", "tools/UnityCI/RevGameGameCiRelease.cs",
                   "tools/UnityCI/gameci_cache.py", "tools/UnityCI/gameci_release.py",
                   "tools/UnityCI/compile_metrics.py", "tools/UnityCI/release.py",
                   "tools/UnityCI/release_asset_bundles.py", "tools/UnityCI/windows-warm-import.ps1",
                   "tools/UnityCI/install-release-editor.ps1"]


def main():
    """推送按完整提交区间比较，PR 按共同祖先，机器人回写按父提交。"""
    event = os.environ["GITHUB_EVENT_NAME"]
    base = os.environ.get("BASE_SHA") or "HEAD^"
    if event == "pull_request":
        base = subprocess.check_output(["git", "merge-base", base, "HEAD"], text=True).strip()
    if event == "push" and os.environ.get("GITHUB_REF") == "refs/heads/main":
        for name, paths in delivery_inputs():
            selected = base == "0" * 40 or changed(base, paths)
            print(f"{name}={str(selected).lower()}")
    for name, project in PROJECTS.items():
        selected = event == "workflow_dispatch" or base == "0" * 40 or changed(base, inputs(project))
        print(f"{name}={str(selected).lower()}")


if __name__ == "__main__":
    main()
