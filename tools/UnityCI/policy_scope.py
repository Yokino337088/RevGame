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


def changed(base, project):
    """关闭重命名合并，让移出某个模块的文件也触发原模块检查。"""
    result = subprocess.run(["git", "diff", "--quiet", "--no-renames", base, "HEAD", "--", *inputs(project)])
    if result.returncode != 1:
        result.check_returncode()
    return result.returncode == 1


def main():
    """推送按完整提交区间比较，PR 按共同祖先，机器人回写按父提交。"""
    event = os.environ["GITHUB_EVENT_NAME"]
    base = os.environ.get("BASE_SHA") or "HEAD^"
    if event == "pull_request":
        base = subprocess.check_output(["git", "merge-base", base, "HEAD"], text=True).strip()
    for name, project in PROJECTS.items():
        selected = event == "workflow_dispatch" or base == "0" * 40 or changed(base, project)
        print(f"{name}={str(selected).lower()}")


if __name__ == "__main__":
    main()
