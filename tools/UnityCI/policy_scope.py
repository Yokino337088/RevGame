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


def unity_inputs():
    """匹配工程脚本、编译依赖、临时注入的编辑器工具和启动场景。"""
    project = "RevGame_Client/UnityProject/RevGame.Unity"
    for suffix in ("cs", "asmdef", "asmref", "rsp", "dll", "winmd"):
        yield f":(glob,icase){project}/**/*.{suffix}"
        yield f":(glob,icase){project}/**/*.{suffix}.meta"
    yield f"{project}/Packages/manifest.json"
    yield f"{project}/Packages/packages-lock.json"
    yield f":(glob){project}/Packages/**/package.json"
    yield f"{project}/ProjectSettings/ProjectSettings.asset"
    yield f"{project}/ProjectSettings/ProjectVersion.txt"
    yield f"{project}/Assets/Scenes/StartScene.unity"
    yield f"{project}/Assets/Scenes/StartScene.unity.meta"
    yield "tools/UnityCI/RevGameGameCiImportProbe.cs"
    yield "tools/UnityCI/RevGameGameCiRelease.cs"
    yield "tools/UnityCI/gameci_release.py"


def patch_inputs():
    """非规则代码、程序集与宿主依赖变化也要签发新宿主身份，提示旧客户端安装新包。"""
    project = "RevGame_Client/UnityProject/RevGame.Unity"
    # 跟 revpatch.host_id 的 Git 输入配套。纯文档、其它工程更新不会误报客户端版本变化。
    for path in ("Assets", "Packages", "ProjectSettings", "csc.rsp"):
        yield f"{project}/{path}"
    yield "tools/Revolution.PatchCompiler"
    yield "tools/RevPatchChecks"
    yield "tools/RevPolicy/revpatch_allowlist.json"
    yield "tools/UnityCI/revpatch_preview.py"
    yield "tools/RevPatchPreview.ps1"
    yield "tools/UnityCI/resource_catalog.py"
    yield "tools/UnityCI/test_catalog_v2.py"
    yield "tools/WebGLPreview/quota"
    for name in ("revpatch.py", "test_revpatch.py", "revpatch_source.json", "patch_public_key.txt", "patch_lan_public_key.txt",
                 "release.py", "release_bundle.py", "gameci_release.py", "policy_scope.py",
                 "RevGameGameCiRelease.cs", "resource_groups.py", "asset_public_key.txt", "resource_ownership.json"):
        yield "tools/UnityCI/" + name
    yield ".github/workflows/revgame-asset-bundles.yml"


def delivery_inputs():
    """只对 main 推送分发构建工作流。原生库输入与 native_windows.py 共用一份定义。"""
    import native_clients
    import native_windows
    from release_asset_bundles import ASSETS, GENERATED, RESOURCE_INPUTS

    yield "native", [*native_windows.INPUTS, *native_windows.PRODUCTS, native_windows.RECEIPT,
                     *native_clients.BUILD_INPUTS, *native_clients.PRODUCTS, native_clients.RECEIPT,
                     "tools/UnityCI/native_windows.py"]
    # 成品、共享映射或下载分组改变时也须核验，不能只看源图。
    # 各类原生增量交付共用 game-assets 的单写者。是否需要构建 AB 仍由独立资源指纹决定。
    yield "assets", [*patch_inputs(), *RESOURCE_INPUTS, (ASSETS / "StreamingAssets").as_posix(),
                     *((ASSETS / name).as_posix() for name in GENERATED),
                     "tools/UnityCI/resource_groups.py", "tools/UnityCI/resource_ownership.json",
                     "tools/UnityCI/asset_public_key.txt", "tools/UnityCI/release_asset_bundles.py",
                     "tools/UnityCI/release.py"]
    # 只收窄自动预热范围。普通运行时脚本仍参加编译检查和四层缓存指纹计算。
    # Editor、插件、程序集定义和导入配置继续预热，避免把导入器变化当成业务改动。
    exclusions = []
    for folder in ("GameScripts", "Revolution/Runtime", "Revolution.Gal/Runtime", "Revolution/Generation",
                   "Revolution.Patch/Runtime"):
        for suffix in ("cs", "cs.meta"):
            exclusions.append(f":(exclude,glob,icase){ASSETS.as_posix()}/{folder}/**/*.{suffix}")
    # 发布目录只装交付副本。公共 StreamingAssets 和同次提交的源资源仍按原规则判断。
    for platform in ("PC", "Android", "WebGL"):
        directory = (ASSETS / "StreamingAssets" / platform).as_posix()
        exclusions.extend((f":(exclude){directory}", f":(exclude){directory}.meta"))
    yield "warm", [ASSETS.parent.as_posix(), *exclusions, ".gitattributes", "tools/UnityCI/RevGameGameCiRelease.cs",
                   "tools/Revolution.PatchCompiler", "tools/UnityCI/revpatch.py",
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
    # 无比较基线、手动验证或编译输入变化时执行完整编译。
    manual = event == "workflow_dispatch"
    compile_unity = manual or base == "0" * 40 or changed(base, unity_inputs())
    print(f"unity={str(compile_unity).lower()}")
    if manual and os.environ.get("MANUAL_TARGET") == "editor":
        return
    patch = manual or base == "0" * 40 or changed(base, patch_inputs())
    print(f"patch={str(patch).lower()}")
    if event == "repository_dispatch" and os.environ.get("DISPATCH_ACTION") == "revgame-native-synced":
        # DLL 由机器人回写，不触发普通 push。只复核新宿主，不递归触发原生库或 AB 回写。
        print(f"assets={str(patch).lower()}")
    if event == "push" and os.environ.get("GITHUB_REF") == "refs/heads/main":
        for name, paths in delivery_inputs():
            selected = base == "0" * 40 or changed(base, paths)
            print(f"{name}={str(selected).lower()}")
    for name, project in PROJECTS.items():
        paths = list(inputs(project))
        # 这两个宿主直接编译当前 native 确定性核心，任何源码改动也会选择它们。
        if name in ("duel", "service"):
            paths.append("RevGame_Client/RevGameCore")
        selected = event == "workflow_dispatch" or base == "0" * 40 or changed(base, paths)
        print(f"{name}={str(selected).lower()}")


if __name__ == "__main__":
    main()
