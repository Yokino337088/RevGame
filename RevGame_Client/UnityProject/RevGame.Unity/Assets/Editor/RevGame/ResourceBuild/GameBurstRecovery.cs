using System;
using System.Collections.Generic;
using System.IO;
using Revolution.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RevGame.Editor
{
    /// <summary>提供 Burst 切换版本后的一次性编辑器恢复入口，由 RevCLI 查询和请求退出。</summary>
    public static class GameBurstRecovery
    {
        /// <summary>Burst 1.8 在需要重启时写入，下一次启动由 Burst 自己消费。</summary>
        private const string RestartMarker = "Library/BurstCache/JIT/DeleteCache.txt";

        /// <summary>退出请求发出后的编辑器时钟秒数，留出时间让 RevCLI 领取回执；零表示没有待退出请求。</summary>
        private static double _exitAt;
        // 原生插件已映射到进程内。开发者明确安装同版库后，可以在安全编辑态请求重启。
        private static bool _nativeRestart;

        /// <summary>只读检查本工程的 Burst 标记和当前能否安全退出。编辑器仍在原会话。</summary>
        [RevAutomationAction("game.burst.restart-status", Environment = "edit", ReadOnly = true, Keys = new string[0],
            Description = "检查 Burst 是否等待重启以及编辑器能否安全退出")]
        public static object RestartStatus(RevAutomationRequest request)
        {
            bool pendingRestart = HasRestartMarker();
            string blocker = pendingRestart ? FindExitBlocker() : "";
            return new Dictionary<string, object>
            {
                ["pendingRestart"] = pendingRestart,
                ["canExit"] = pendingRestart && blocker.Length == 0,
                ["blockedBy"] = blocker,
                ["exitScheduled"] = _exitAt != 0
            };
        }

        /// <summary>有 Burst 标记且无未保存内容时预约退出，返回接单结果。调用方随后用 RevCLI connect 重开同一工程。</summary>
        [RevAutomationAction("game.burst.exit-for-restart", Environment = "edit", Confirm = true, Keys = new string[0],
            Description = "仅在 Burst 等待重启且编辑器没有未保存工作时退出，随后用 RevCLI connect 重开")]
        public static object ExitForRestart(RevAutomationRequest request)
        {
            if (!HasRestartMarker())
            {
                throw new InvalidOperationException("当前工程没有 Burst 重启标记，编辑器将保持打开。");
            }

            return ScheduleExit(nativeRestart: false);
        }

        /// <summary>替换决斗 DLL 后按正常退出流程释放旧映射。保留现场校验和迟到复核。</summary>
        [RevAutomationAction("game.duel.native-exit-for-restart", Environment = "edit", Confirm = true, Keys = new string[0],
            Description = "决斗原生库已更换时安全退出当前工程，随后由 RevCLI connect 重开")]
        public static object ExitForDuelNativeRestart(RevAutomationRequest request)
        {
            return ScheduleExit(nativeRestart: true);
        }

        /// <summary>先确认没有未保存的 Unity 数据，再预约一次可由 CLI 收到回执的退出。</summary>
        private static object ScheduleExit(bool nativeRestart)
        {
            string blocker = FindExitBlocker(allowAtlasPacking: nativeRestart);
            if (blocker.Length > 0)
            {
                throw new InvalidOperationException("暂不能退出编辑器：" + blocker);
            }

            if (_exitAt == 0)
            {
                _nativeRestart = nativeRestart;
                _exitAt = EditorApplication.timeSinceStartup + 1;
                EditorApplication.update += ExitWhenReady;
            }

            return new Dictionary<string, object> { ["exitScheduled"] = true };
        }

        /// <summary>查询本工程生成目录中的标记，由 Burst 自己管理其内容和生命周期。</summary>
        private static bool HasRestartMarker()
        {
            return File.Exists(Path.Combine(Application.dataPath, "..", RestartMarker));
        }

        /// <summary>找出会阻止安全退出的活动或未保存内容。空字符串代表本轮检查可以退出。</summary>
        private static string FindExitBlocker(bool allowAtlasPacking = false)
        {
            if (Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode ||
                EditorApplication.isCompiling || EditorApplication.isUpdating || BuildPipeline.isBuildingPlayer)
            {
                return "编辑器正在运行、编译、导入或构建";
            }

            if (PrefabStageUtility.GetCurrentPrefabStage() != null)
            {
                return "请先退出 Prefab 编辑模式";
            }

            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (scene.isDirty)
                {
                    return "场景有未保存的改动：" + scene.name;
                }
            }

            // Exit 不会弹保存提示。保护可写回工程的原生资产、Prefab 和导入设置。
            // Shader 等源文件的导入结果可能被 Unity 标脏，源文件本身由磁盘内容决定。
            foreach (UnityEngine.Object asset in Resources.FindObjectsOfTypeAll<UnityEngine.Object>())
            {
                if (!EditorUtility.IsPersistent(asset) || !EditorUtility.IsDirty(asset))
                {
                    continue;
                }

                string path = AssetDatabase.GetAssetPath(asset);
                if (allowAtlasPacking && asset is UnityEngine.U2D.SpriteAtlas &&
                    path == "Assets/GameRes/Art/Pvp/Duel/Animations/DuelFighters.spriteatlasv2")
                {
                    // Play 退出会把图集 V2 的打包对象标脏。先走 Unity 的正常保存检查，保留实际用户修改。
                    AssetImporter importer = AssetImporter.GetAtPath(path);
                    if (importer != null && EditorUtility.IsDirty(importer))
                    {
                        return "图集导入设置有未保存的改动：" + path;
                    }
                    continue;
                }
                if ((path.StartsWith("Assets/", StringComparison.Ordinal) ||
                    path.StartsWith("Packages/", StringComparison.Ordinal) ||
                    path.StartsWith("ProjectSettings/", StringComparison.Ordinal)) &&
                    (AssetDatabase.IsNativeAsset(asset) || asset is AssetImporter || path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)))
                {
                    return "资产有未保存的改动：" + path;
                }
            }

            return "";
        }

        /// <summary>回执发出后再检查一次现场。若期间开始编辑或构建，则取消退出。</summary>
        private static void ExitWhenReady()
        {
            if (EditorApplication.timeSinceStartup < _exitAt)
            {
                return;
            }

            EditorApplication.update -= ExitWhenReady;
            _exitAt = 0;
            bool nativeRestart = _nativeRestart;
            _nativeRestart = false;
            string blocker = FindExitBlocker(allowAtlasPacking: nativeRestart);
            if ((!nativeRestart && !HasRestartMarker()) || blocker.Length > 0)
            {
                Debug.LogWarning("编辑器已取消退出：" + (blocker.Length > 0 ? blocker : "重启标记已不存在"));
                return;
            }

            if (nativeRestart && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return;
            }
            EditorApplication.Exit(0);
        }
    }
}
