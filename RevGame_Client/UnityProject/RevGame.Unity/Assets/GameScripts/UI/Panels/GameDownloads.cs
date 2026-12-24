using System;
using System.IO;
using RevGame.Core;
using RevGame.Flow;
using Revolution;
using UnityEngine;

namespace RevGame.UI
{
    /// <summary>统一管理可选玩法的下载确认、进度和重试，完整包直接进入玩法。</summary>
    public static partial class GameDownloads
    {
        /// <summary>包含等待玩家选择的阶段，避免多次点击重复弹窗。</summary>
        private static bool _opening;
        /// <summary>设置窗口从管理和修复返回后重读实际文件。</summary>
        public static event Action Changed;

        /// <summary>等待全局确认框交付结果，返回键和取消都不会开始下载。</summary>
        private static async RevTask<bool> Ask(string title, string message, string accept)
        {
            bool? answer = null;
            using var prompt = new GameConfirmation(title, message, accept, "取消",
                () => answer = true, () => answer = false, () => answer = false);
            while (!answer.HasValue)
            {
                await RevTask.Yield();
            }
            await RevTask.Yield();
            return answer == true;
        }

        /// <summary>所有入口等待同一批资源，只有完整校验后才允许加载图集。</summary>
        public static async RevTask<bool> RequireAsync(string group)
        {
            if (!RevBundleGroups.Enabled)
            {
                return true;
            }
            if (_opening)
            {
                return false;
            }
            _opening = true;
            try
            {
                string title = group == "Endless" ? "无尽模式" : group == "Pvp" ? "围棋与决斗" :
                    group == "Memories" ? "鸦鸦回忆" : group == "Cottage" ? "小屋剧情" : "全部可选资源";
                if (group != null && group.StartsWith("Chapter", StringComparison.Ordinal))
                {
                    title = "远征第" + group.Substring(7) + "章";
                }
                // 备战中返回大厅后，先让旧请求完成取消，再启动玩家指定的下载。
                while (RevBundleGroups.Busy)
                {
                    await RevTask.Yield();
                }
                long bytes = RevBundleGroups.MissingBytes(group);
                if (bytes > 0 && !await Ask(title, $"需下载 {bytes / 1000000f:F2} MB，完成后可离线使用。", "下载"))
                {
                    return false;
                }
                while (true)
                {
                    string failure;
                    try
                    {
                        using var progress = new GameConfirmation(title, "正在校验资源…", null, "取消");
                        int last = -1;
                        // 进度有整数变化时才刷新，避免逐帧创建文本。
                        void Report(long done, long total)
                        {
                            int percent = total > 0 ? (int)(100 * done / total) : 100;
                            if (last != percent && progress.IsVisible)
                            {
                                last = percent;
                                RevUI.Get<GameMessageBoxPanel>().ShowDownload(progress, percent);
                            }
                        }
                        await RevBundleGroups.EnsureGroupAsync(group, Report, () => !progress.IsOpen);
                        progress.Dispose();
                        await RevTask.Yield();
                        return true;
                    }
                    catch (OperationCanceledException)
                    {
                        return false;
                    }
                    catch (Exception error)
                    {
                        RevLog.Warn(error.Message, "RevGame");
                        failure = error is UnauthorizedAccessException ? "请将游戏移到有写入权限的目录后重启。" :
                            "请检查网络连接、可用空间和目录写入权限。";
                    }
                    if (!await Ask("下载失败", failure, "重试"))
                    {
                        return false;
                    }
                }
            }
            finally
            {
                _opening = false;
                Changed?.Invoke();
            }
        }

        /// <summary>玩家主动选择更新时才访问远端最新索引，失败时仍保留已安装版本。</summary>
        private static async RevTask UpdateAsync()
        {
            if (_opening)
            {
                return;
            }
            _opening = true;
            try
            {
                using var progress = new GameConfirmation("更新全部可选资源", "正在检查版本…", null, "取消");
                int last = -1;
                bool updated = await RevBundleGroups.UpdateAsync((done, total) =>
                {
                    int percent = (int)(100 * done / Math.Max(1, total));
                    if (percent != last && progress.IsVisible)
                    {
                        last = percent;
                        RevUI.Get<GameMessageBoxPanel>().ShowDownload(progress, percent);
                    }
                }, () => !progress.IsOpen);
                progress.Dispose();
                new GameConfirmation("资源管理", updated ? "更新完成，重启游戏后使用新资源。" : "当前已是最新版本。", null, "关闭");
            }
            catch (OperationCanceledException)
            {
                // 用户返回时保留已校验的文件。
            }
            catch (Exception error)
            {
                RevLog.Warn(error.Message, "RevGame");
                new GameConfirmation("更新失败", error is InvalidDataException ? error.Message : "请检查网络和目录权限。", null, "关闭");
            }
            finally
            {
                _opening = false;
                Changed?.Invoke();
            }
        }

        /// <summary>管理只允许在空闲大厅执行，防止误删使用中的对局文件。</summary>
        public static string Manage()
        {
            var flow = RevServices.GetRequired<GameFlow>();
            if (!RevBundleGroups.Enabled)
            {
                return RevBundleGroups.Status();
            }
            if (_opening || flow.Screen != GameScreen.Home || flow.IsTransitioning)
            {
                const string message = "请返回空闲大厅后管理资源";
                new GameConfirmation("资源管理", message, null, "关闭");
                return message;
            }
            new GameConfirmation("资源管理", RevBundleGroups.Status(), "下载与更新", "清理资源",
                () => new GameConfirmation("可选资源", "下载修复当前版本，或检查并下载新版全部可选资源。", "下载修复", "更新全部",
                    () => RequireAsync(null).Forget(), () => UpdateAsync().Forget()), () =>
                {
                    new GameConfirmation("清理可选资源", "下次进入相关玩法时需要重新下载。", "确认清理", "取消", () =>
                    {
                        if (!_opening && flow.Screen == GameScreen.Home && !flow.IsTransitioning)
                        {
                            try
                            {
                                RevBundleGroups.Clear();
                                Changed?.Invoke();
                                new GameConfirmation("资源管理", RevBundleGroups.Status(), null, "关闭");
                            }
                            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                            {
                                new GameConfirmation("部分资源正在使用", "请重启游戏后再清理。", null, "关闭");
                            }
                        }
                    });
                });
            return RevBundleGroups.Status();
        }
    }
}
