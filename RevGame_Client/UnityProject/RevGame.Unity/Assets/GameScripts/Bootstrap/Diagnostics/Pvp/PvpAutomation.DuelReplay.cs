#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Collections.Generic;
using System.IO;
using RevGame.Pvp.Duel;
using RevGame.Services;
using RevGame.View;
using Revolution;
using UnityEngine;

namespace RevGame.Pvp
{
    public static partial class PvpAutomation
    {
        /// <summary>真实保存和读取使用本轮独占磁盘目录，读取播放者的原生终局。</summary>
        private static void RegisterDuelReplayCheck()
        {
            RevRuntimeAutomation.Register("pvp.duel-replay-test-arm", "仅隔离 Play 选择独立的本机回放目录",
                Empty, _ =>
                {
                    if (!RevServices.GetRequired<StoryProgress>().IsIsolated)
                    {
                        return Result(false, "只允许隔离 Play");
                    }
                    DuelReplayStore.TestDirectory ??= Path.Combine(Application.temporaryCachePath, "RevGameReplayCheck-" + Guid.NewGuid().ToString("N"));
                    return Result(true, "已选择隔离存档");
                }, owner: Owner);
            RevRuntimeAutomation.Register("pvp.duel-replay-state", "只读实际存档头和播放到的已校验帧",
                Empty, _ =>
                {
                    var view = UnityEngine.Object.FindObjectOfType<PvpDuelView>();
                    var info = DuelReplayStore.TestDirectory == null ? null : DuelReplayStore.List();
                    return new Dictionary<string, object>
                    {
                        ["isolated"] = DuelReplayStore.TestDirectory != null,
                        ["count"] = info?.Count ?? 0,
                        ["savedFrame"] = info?.Count > 0 ? info[0].frames : 0,
                        ["savedResult"] = info?.Count > 0 ? info[0].result : 0,
                        ["savedHash"] = info?.Count > 0 ? info[0].hash : 0,
                        ["screen"] = Flow.Screen.ToString(),
                        ["transitioning"] = Flow.IsTransitioning,
                        ["frame"] = view?.ReplaySnapshotForCheck.Frame ?? 0,
                        ["result"] = view?.ReplaySnapshotForCheck.Result ?? 0,
                        ["hash"] = view?.ReplaySnapshotForCheck.Hash ?? 0,
                        ["error"] = view?.ReplayErrorForCheck ?? "",
                        ["resultVisible"] = view?.HudPanel?.ResultVisible ?? false,
                        ["canSave"] = Service.CanSaveDuelReplay
                    };
                }, readOnly: true, owner: Owner);
        }

        /// <summary>只在本次会话退出时清理自己创建的隔离文件。玩家目录未被测试接管。</summary>
        private static void ReleaseDuelReplayCheck()
        {
            string directory = DuelReplayStore.TestDirectory;
            DuelReplayStore.TestDirectory = null;
            if (directory == null || !Directory.Exists(directory))
            {
                return;
            }
            try
            {
                foreach (string path in Directory.EnumerateFiles(directory))
                {
                    File.Delete(path);
                }
                Directory.Delete(directory, false);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                RevLog.Warn("隔离回放目录清理失败：" + error.Message, "Pvp");
            }
        }
    }
}
#endif
