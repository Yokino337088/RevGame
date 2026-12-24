#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Collections.Generic;
using System.IO;
using RevGame.Core;
using RevGame.Pvp.Duel;
using RevGame.Services;
using RevGame.UI;
using RevGame.View;
using Revolution;
using UnityEngine;

namespace RevGame.Pvp
{
    /// <summary>用隔离存档、真实对局与播放器快照验收决斗回放。</summary>
    public static partial class PvpAutomation
    {
        /// <summary>区分本轮录像目录与正式存档；后缀为各次试验独占的 GUID。</summary>
        private const string ReplayCheckFolderPrefix = "RevGameReplayCheck-";

        /// <summary>登记隔离准备、原生回放状态和清理。GM 与原 RevMCP 入口调用这一组能力。</summary>
        private static void RegisterDuelReplayCheck()
        {
            RevRuntimeAutomation.Register("pvp.duel-replay-test-arm", "仅隔离 Play 选择独立的本机回放目录",
                Empty, _ =>
                {
                    if (!RevServices.GetRequired<StoryProgress>().IsIsolated)
                    {
                        return Result(false, "只允许隔离 Play");
                    }
                    DuelReplayStore.TestDirectory ??= Path.Combine(Application.temporaryCachePath, ReplayCheckFolderPrefix + Guid.NewGuid().ToString("N"));
                    return Result(true, "已选择隔离存档");
                }, owner: Owner);
            RevRuntimeAutomation.Register("pvp.duel-replay-preview", "隔离回放目录中预览七条样例，关闭档案后恢复",
                Empty, _ =>
                {
                    var archive = UnityEngine.Object.FindObjectOfType<DuelReplayLibraryPart>();
                    bool shown = RevServices.GetRequired<StoryProgress>().IsIsolated && archive != null && archive.PreviewRowsForCheck();
                    return Result(shown, shown ? "已显示回放样例" : "请先准备隔离录像并打开回放档案");
                }, owner: Owner);
            // 下次授权才换链，避免中途重置操作序号。
            RevRuntimeAutomation.Register("pvp.duel-link-primary", "下次决斗使用单KCP", Empty, _ =>
            {
                RevGame.Pvp.Networking.FantasyGoTransport.PreferredLink = 0;
                return Result(true, "下一次决斗授权使用单KCP");
            }, owner: Owner);
            // 下次授权才换链，避免中途重置操作序号。
            RevRuntimeAutomation.Register("pvp.duel-link-dual", "下次决斗使用双KCP", Empty, _ =>
            {
                RevGame.Pvp.Networking.FantasyGoTransport.PreferredLink = 1;
                return Result(true, "下一次决斗授权使用双KCP");
            }, owner: Owner);
            // 下次授权才换链，避免中途重置操作序号。
            RevRuntimeAutomation.Register("pvp.duel-link-udp", "下次决斗使用实时UDP", Empty, _ =>
            {
                RevGame.Pvp.Networking.FantasyGoTransport.PreferredLink = 2;
                return Result(true, "下一次决斗授权使用实时UDP");
            }, owner: Owner);
            // 决斗网络诊断，不写入权威世界。
            RevRuntimeAutomation.Register("pvp.duel-net-stats", "决斗网络诊断", Empty, _ =>
            {
                var service = RevServices.GetRequired<PvpService>();
                return Result(true, service.NetworkStats);
            }, owner: Owner);
            // 决斗预测统计，不写入权威世界。
            RevRuntimeAutomation.Register("pvp.duel-net-prediction", "决斗预测统计", Empty, _ =>
            {
                var service = RevServices.GetRequired<PvpService>();
                return Result(true, service.NetworkStats);
            }, owner: Owner);
            // 决斗网络面板开启，不写入权威世界。
            RevRuntimeAutomation.Register("pvp.duel-net-show", "决斗网络面板开启", Empty, _ =>
            {
                var service = RevServices.GetRequired<PvpService>();
                service.NetworkPanel = true;
                return Result(true, service.NetworkStats);
            }, owner: Owner);
            // 决斗网络面板关闭，不写入权威世界。
            RevRuntimeAutomation.Register("pvp.duel-net-hide", "决斗网络面板关闭", Empty, _ =>
            {
                var service = RevServices.GetRequired<PvpService>();
                service.NetworkPanel = false;
                return Result(true, service.NetworkStats);
            }, owner: Owner);
            // 决斗网络统计重置，不写入权威世界。
            RevRuntimeAutomation.Register("pvp.duel-net-reset", "决斗网络统计重置", Empty, _ =>
            {
                var service = RevServices.GetRequired<PvpService>();
                service.ResetNetworkStats();
                return Result(true, service.NetworkStats);
            }, owner: Owner);
            RevRuntimeAutomation.Register("pvp.duel-replay-state", "只读实际存档头、显示的列表行和播放到的已校验帧",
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
                        ["canSave"] = Service.CanSaveDuelReplay,
                        ["archive"] = UnityEngine.Object.FindObjectOfType<DuelReplayLibraryPart>()?.RowsSnapshotForCheck()
                    };
                }, readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("pvp.duel-replay-test-cleanup", "回到空闲大厅后清理本轮隔离录像；可重复调用",
                Empty, _ => CleanupDuelReplayCheck(), owner: Owner);
        }

        /// <summary>复位前确认已经离开实战、结算或回放，避免界面中途切换档案目录。</summary>
        private static object CleanupDuelReplayCheck()
        {
            if (DuelReplayStore.TestDirectory == null)
            {
                return Result(true, "隔离录像已清理");
            }
            if (!RevServices.GetRequired<StoryProgress>().IsIsolated || Flow.Screen != GameScreen.Home || Flow.IsTransitioning)
            {
                return Result(false, "请先结束对局或回放并等待返回隔离大厅");
            }
            bool cleared = TryClearDuelReplayCheck(out string reason);
            return Result(cleared, cleared ? "隔离录像已清理" : reason);
        }

        /// <summary>退出 Play 时补收本轮录像。失败时保留目录身份，便于定位落盘残留。</summary>
        private static void ReleaseDuelReplayCheck()
        {
            if (!TryClearDuelReplayCheck(out string reason))
            {
                RevLog.Warn(reason, "Pvp");
            }
        }

        /// <summary>只删除本次在临时目录创建的录像文件，成功后才归还存档路径选择权。</summary>
        private static bool TryClearDuelReplayCheck(out string reason)
        {
            string directory = DuelReplayStore.TestDirectory;
            reason = string.Empty;
            if (directory == null)
            {
                return true;
            }
            try
            {
                string full = Path.GetFullPath(directory);
                string folder = Path.GetFileName(full);
                if (!string.Equals(Path.GetDirectoryName(full), Path.GetFullPath(Application.temporaryCachePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.Ordinal) ||
                    !folder.StartsWith(ReplayCheckFolderPrefix, StringComparison.Ordinal) ||
                    !Guid.TryParseExact(folder.Substring(ReplayCheckFolderPrefix.Length), "N", out _))
                {
                    reason = "隔离录像目录校验失败";
                    return false;
                }
                if (Directory.Exists(full))
                {
                    foreach (string path in Directory.EnumerateFiles(full))
                    {
                        File.Delete(path);
                    }
                    Directory.Delete(full, false);
                }
                DuelReplayStore.TestDirectory = null;
                return true;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is ArgumentException)
            {
                reason = "隔离回放目录清理失败：" + error.Message;
                return false;
            }
        }
    }
}
#endif
