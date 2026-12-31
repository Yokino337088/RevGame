"""把每个稀疏检出任务的磁盘依赖与工作流声明核对，不依赖 Runner 上额外安装 YAML 包。"""

from pathlib import Path, PurePosixPath
import re
import unittest

import native_clients
import native_windows
import offline_delivery
import release
import release_asset_bundles as ab


# 只列运行时必须落盘的输入。git ls-tree 读取的树对象无需展开为工作区文件。
PROJECT = release.PROJECT.relative_to(release.REPO).as_posix()
# 资源校验会解压映射并比较所有公共路径常量，缺一项都无法复用旧包。
PUBLIC = [f"{PROJECT}/Assets/{relative}" for relative in ab.GENERATED]
# 两个原生 Player 与签名作业都要从同一输入重新生成桥，规避只在本地能找到编译器的情况。
PATCH = ["tools/UnityCI/revpatch.py", "tools/UnityCI/resource_catalog.py",
         "tools/UnityCI/patch_public_key.txt", "tools/UnityCI/patch_lan_public_key.txt",
         "tools/Revolution.PatchCompiler/global.json", f"{PROJECT}/Assets/GameScripts/Core/GameRulesPatch.g.cs"]
# 同步检测和正式出包共用两份构建回执、生成配置和各平台实际插件。
NATIVE = [native_windows.RECEIPT, *native_windows.PRODUCTS, "tools/UnityCI/native_windows.py",
          native_clients.RECEIPT, *native_clients.PRODUCTS, "tools/UnityCI/native_clients.py"]
# 检出范围的变更应同时更新相应任务的实际输入，避免只在正式出包时暴露缺失。
# 两个检出目录分别构建当前和历史服务端，共享规则路径必须同时存在。
LINK = ["RevGame_Server/RevGame.Server/Server/Main/Main.csproj",
        "RevGame_Server/RevGame.Server/Server/Entity/Pvp/DuelJournal.cs",
        f"{PROJECT}/Assets/GameScripts/Pvp/Duel/DuelFrames.cs"]
INPUTS = {
    ("duel-link", "build"): [*LINK, "RevGame_Client/RevGameCore/CMakeLists.txt",
                             "RevGame_Server/RevGame.Server/Tools/GoRelayProbe/DuelLinkSample.cs",
                             "tools/DuelPredictionChecks/kcp_compare.py"],
    ("duel-link", "build-baseline"): LINK,
    ("duel-stream", "build-baseline"): LINK,
    ("duel-stream", "build"): [*LINK, "RevGame_Client/RevGameCore/CMakeLists.txt",
                               "RevGame_Server/RevGame.Server/Tools/GoRelayProbe/DuelTrial.cs",
                               "tools/DuelPredictionChecks/kcp_compare.py", "tools/DuelPredictionChecks/transport_trial.py"],
    ("asset-bundles", "detect"): [*PUBLIC, "tools/UnityCI/release_asset_bundles.py",
                                  *[f"{PROJECT}/Assets/StreamingAssets/{platform}/BuildManifest.json"
                                    for platform in ab.TARGETS]],
    ("asset-bundles", "build"): ["tools/font-subset.py", "tools/font-subset-requirements.txt",
                                 "tools/UnityCI/gameci_cache.py", f"{PROJECT}/Packages/manifest.json"],
    ("asset-bundles", "distribute"): [*PUBLIC, *PATCH, ".codex/rev-policy.json", "tools/RevPolicy/ownership.py",
                                      f"{PROJECT}/ProjectSettings/EditorBuildSettings.asset", "tools/UnityCI/resource_groups.py", "tools/UnityCI/resource_ownership.json", "tools/UnityCI/asset_public_key.txt",
                                      *[f"{PROJECT}/Assets/StreamingAssets/{name}/BuildManifest.json"
                                        for name in ("PC", "Android")]],
    ("asset-bundles", "publish"): [*PUBLIC, "tools/UnityCI/release_asset_bundles.py", "tools/RevPolicy/check.py"],
    ("lan-bridge", "windows"): ["tools/RevGameLanBridge/RevGameLanBridge.csproj",
                                "tools/RevGameLanBridge/Program.cs", "tools/RevGameLanBridge/BridgeRoom.cs",
                                "tools/RevGameLanBridgeChecks/RevGameLanBridgeChecks.csproj",
                                "tools/RevGameLanBridgeChecks/Program.cs"],
    ("bundle-release", "prepare-release-tag"): ["tools/UnityCI/publish_bundle.sh"],
    ("bundle-release", "publish"): [native_windows.RECEIPT, "tools/UnityCI/release_bundle.py",
                                    "tools/UnityCI/publish_bundle.sh"],
    # 编译检查在完整工程内注入导入探针和出包入口，再核对首场景。
    ("policy", "import"): [
        # ProjectVersion.txt 由工作流写入，检出时需要的是原始工程设置。
        f"{PROJECT}/Packages/manifest.json", f"{PROJECT}/ProjectSettings/ProjectSettings.asset",
        f"{PROJECT}/Assets/Scenes/StartScene.unity", f"{PROJECT}/Assets/Scenes/StartScene.unity.meta",
        "tools/UnityCI/RevGameGameCiImportProbe.cs", "tools/UnityCI/RevGameGameCiRelease.cs",
        "tools/UnityCI/gameci_release.py", "tools/UnityCI/release.py"],
    # 自动预热的第二种检出只算精确键，命中后仍下载目标包进行字节校验。
    ("gameci-personal-release", "release-probe"): [
        "tools/UnityCI/gameci_cache.py", "tools/UnityCI/release.py",
        f"{PROJECT}/Packages/manifest.json", f"{PROJECT}/ProjectSettings/ProjectSettings.asset"],
    ("gameci-personal-release", "release"): [
        *PUBLIC, *PATCH, *NATIVE, "tools/UnityCI/RevGameGameCiRelease.cs", "tools/UnityCI/windows-warm-import.ps1",
        "tools/UnityCI/release_asset_bundles.py", "tools/UnityCI/gameci_release.py",
        "tools/UnityCI/gameci_cache.py", "tools/UnityCI/compile_metrics.py",
        Path(offline_delivery.__file__).resolve().relative_to(release.REPO).as_posix(),
        Path(offline_delivery.offline_bundle.__file__).resolve().relative_to(release.REPO).as_posix(),
    ],
    # Playit 命中缓存时仍需启动脚本，冷构建还需要服务端、共享棋规和原生库测试源码。
    ("playit", "server"): [
        ".github/scripts/revgame_playit.py",
        "RevGame_Server/RevGame.Server/Server/Main/Main.csproj",
        "RevGame_Server/RevGame.Server/Server/Entity/Entity.csproj",
        "RevGame_Server/RevGame.Server/Server/Entity/Fantasy.config",
        "RevGame_Server/RevGame.Server/Server/Hotfix/Hotfix.csproj",
        "RevGame_Client/RevGameCore/CMakeLists.txt",
        "RevGame_Client/RevGameCore/Source/GameCoreExport.cpp",
        "RevGame_Client/RevGameCore/Tests/PipeChecks.cpp",
        f"{PROJECT}/Assets/GameScripts/Pvp/Core/GoCore.cs",
        f"{PROJECT}/Assets/GameScripts/Pvp/Duel/DuelFrames.cs",
    ],
    # 门禁本身会读取章节主清单、网页模板、技能和各条流水线的依赖。
    ("policy", "revgame-policy"): [
        *PATCH, "tools/WebGLPreview/quota/worker.mjs", "tools/WebGLPreview/quota/manifest.mjs",
        "tools/WebGLPreview/quota/test-manifest.mjs", "tools/UnityCI/test_catalog_v2.py",
        ".agents/plugins/marketplace.json", ".codex/skills/revolution.lock.json",
        ".codex/rev-policy.json", ".githooks/pre-commit", "AGENTS.md",
        "tools/RevPolicy/check.py", "tools/UnityCI/test_release_checkout.py",
        f"{PROJECT}/Assets/WebGLTemplates/RevGameFullscreen/index.html",
        *[f"{PROJECT}/Assets/StreamingAssets/{name}/{file}" for name in ("PC", "Android")
          for file in ("BuildManifest.json", f"{name}.manifest")]],
    # 两套离线回归都要覆盖工程入口、链接源码和远征运行时读取的数据表。
    ("policy", "offline-rules"): [
        "RevGame_Client/Tests/CombatAttackRegression/CombatAttackRegression.csproj",
        "RevGame_Client/Tests/CombatAttackRegression/Program.cs",
        "tools/PvpRulesChecks/PvpRulesChecks.csproj", "tools/PvpRulesChecks/Program.cs",
        f"{PROJECT}/Assets/GameScripts/Generated/BattleDataTables.cs",
        f"{PROJECT}/Assets/GameScripts/Services/Pvp/PvpTutorial.cs",
        f"{PROJECT}/Assets/Revolution/Runtime/RevTask/RevTask.cs",
        f"{PROJECT}/Assets/GameRes/Data/PieceConfig.txt", f"{PROJECT}/Assets/GameRes/Data/BalanceRule.txt"],
    ("policy", "duel-prediction"): [
        "RevGame_Client/RevGameCore/CMakeLists.txt",
        "RevGame_Server/RevGame.Server/Server/Entity/Pvp/DuelJournal.cs",
        "tools/DuelPredictionChecks/DuelPredictionChecks.csproj", "tools/DuelPredictionChecks/Program.cs",
        f"{PROJECT}/Assets/GameScripts/Pvp/Core/GoCore.cs", f"{PROJECT}/Assets/GameScripts/Pvp/Duel/DuelFrames.cs",
        f"{PROJECT}/Assets/Plugins/RevGameCore/x86_64/RevGameCore.dll",
    ],
    ("policy", "pvp-service"): [
        "RevGame_Client/RevGameCore/CMakeLists.txt",
        "tools/PvpServiceChecks/PvpServiceChecks.csproj", "tools/PvpServiceChecks/Stubs.cs",
        f"{PROJECT}/Assets/GameScripts/Pvp/Agent/PvpAgentSettingsStore.cs",
        f"{PROJECT}/Assets/GameScripts/Services/Pvp/PvpService.Duel.cs",
        f"{PROJECT}/Assets/Revolution/Runtime/RevTask/RevTask.cs",
        f"{PROJECT}/Assets/Revolution/Runtime/RevSave/RevFileSave.cs",
    ],
    # 缓存维护作业只运行标准库脚本，需保证脚本实际落在检出范围内。
    ("cache-maintenance", "maintain"): ["tools/UnityCI/cache_maintenance.py"],
    ("native-windows", "detect"): NATIVE,
    ("release-checks", "ci"): [*NATIVE, "tools/UnityCI/release_checks.py"],
    ("revolution-compatibility", "source"): [f"{PROJECT}/Assets/Revolution/PACKAGE_VERSION.txt"],
    ("webgl-browser-smoke", "browser-smoke"): ["tools/WebGLPreview/prepare-github-pages.mjs",
        "tools/WebGLPreview/smoke-github-pages.mjs", "tools/WebGLPreview/package-lock.json"],
    ("webgl-publish-pages", "publish-pages"): ["tools/WebGLPreview/prepare-github-pages.mjs"],
}


class CheckoutTests(unittest.TestCase):
    """检查项目当前使用的单行路径和多行目录清单，兼容目录锥形模式。"""

    def test_sparse_inputs(self):
        """逐任务核对磁盘文件、精确路径及锥形模式下祖先目录的直接文件。"""
        seen = set()
        for file in (release.REPO / ".github/workflows").glob("revgame-*.yml"):
            source = file.read_text(encoding="utf-8").splitlines()
            job = None
            for index, line in enumerate(source):
                match = re.fullmatch(r"  ([\w-]+):\s*", line)
                if match:
                    job = match[1]
                if not line.startswith("          sparse-checkout: "):
                    continue
                key = (file.stem.removeprefix("revgame-"), job)
                # 同任务的第二份检出只编译历史服务端，探针来自第一份。
                if key in (("duel-link", "build"), ("duel-stream", "build")) and key in seen:
                    key = (key[0], "build-baseline")
                # 同一出包任务中，普通检出与自动预热探测使用互斥条件。
                if key == ("gameci-personal-release", "release") and key in seen:
                    key = (key[0], "release-probe")
                seen.add(key)
                value = line.split(": ", 1)[1].strip()
                entries = [] if value == "|" else [value]
                for entry in source[index + 1:]:
                    if not entry.startswith("            "):
                        break
                    entries.append(entry.strip())
                roots = [PurePosixPath(entry.strip("/")) for entry in entries]
                step = source[index + 1:]
                end = next((i for i, row in enumerate(step) if row.startswith("      - ")), len(step))
                cone = not any(row.strip() == "sparse-checkout-cone-mode: false" for row in step[:end])
                # 未登记的任务在末尾统一列出差集，避免首个 KeyError 遮住其他遗漏。
                if key not in INPUTS:
                    continue
                for name in INPUTS[key]:
                    with self.subTest(workflow=key, path=name):
                        path = PurePosixPath(name)
                        # 由云端回写生成的回执或资源清单可能尚待补齐，仍必须声明其检出位置。
                        if not ((key == ("asset-bundles", "detect") and path.name == "BuildManifest.json")
                                or name == native_clients.RECEIPT):
                            self.assertTrue((release.REPO / path).is_file())
                        self.assertTrue(any(path.is_relative_to(root) or
                                            (cone and root.is_relative_to(path.parent)) for root in roots))
        self.assertEqual(seen, set(INPUTS))
