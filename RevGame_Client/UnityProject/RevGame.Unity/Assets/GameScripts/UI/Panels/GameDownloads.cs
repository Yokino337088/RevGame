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
        /// <summary>版本更新与分包确认互斥，不能同时开启两个指向同一缓存的任务。</summary>
        internal static bool Managing => _opening;
        /// <summary>设置窗口从管理和修复返回后重读实际文件。</summary>
        public static event Action Changed;

        /// <summary>只识别下载器的分包终止回执，普通目录权限和网络错误仍走原来的提示。</summary>
        internal static bool IsBudgetDenied(Exception error)
        {
            return error is IOException && error.Message.StartsWith("资源下载失败 ", StringComparison.Ordinal)
                && error.Message.EndsWith(" HTTP=401", StringComparison.Ordinal);
        }

        /// <summary>限额和服务异常都保留本地资源，只有玩家主动确认才打开客户端下载页。</summary>
        internal static bool ShowBudgetNotice(Exception error)
        {
            bool exhausted = IsBudgetDenied(error);
            if (!exhausted && !(error is IOException && error.Message.StartsWith("资源下载失败 ", StringComparison.Ordinal)
                && error.Message.EndsWith(" HTTP=410", StringComparison.Ordinal)))
            {
                return false;
            }
            string message = exhausted ? "本月分包下载额度不足，下月恢复。已下载内容仍可游玩。" :
                "暂时无法获取分包，请稍后重试。已下载内容仍可游玩。";
            new GameConfirmation("资源下载", message, "下载完整版", "关闭",
                () => Application.OpenURL("https://github.com/Yokino337088/RevGame/releases"));
            return true;
        }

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

        /// <summary>已验收的组直接进入，冷启动静默恢复已验记录，只在实际下载时显示进度。</summary>
        public static async RevTask<bool> RequireAsync(string group)
        {
            if (RevServices.GetRequired<GameFlow>().Updates.Busy)
            {
                return false;
            }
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
                    group == "ProjectBook" ? "项目开源" : group == "Memories" ? "鸦鸦回忆" : group == "Cottage" ? "小屋剧情" : "全部可选资源";
                if (group != null && group.StartsWith("Chapter", StringComparison.Ordinal))
                {
                    title = "远征第" + group.Substring(7) + "章";
                }
                // 备战中返回大厅后，先让旧请求完成取消，再启动玩家指定的下载。
                while (RevBundleGroups.Busy)
                {
                    await RevTask.Yield();
                }
                if (RevBundleGroups.IsGroupReady(group))
                {
                    return true;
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
                        // 重启后本地文件尚未挂载，静默恢复记录。遇到损坏需要补下载时再显示进度。
                        GameConfirmation progress = null;
                        int last = -1;
                        // 进度有整数变化时才刷新，避免逐帧创建文本。
                        void Report(long done, long total)
                        {
                            if (total <= 0)
                            {
                                return;
                            }
                            progress ??= new GameConfirmation(title, "正在下载资源…", null, "取消");
                            int percent = (int)(100 * done / total);
                            if (last != percent && progress.IsVisible)
                            {
                                last = percent;
                                RevUI.Get<GameMessageBoxPanel>().ShowDownload(progress, percent);
                            }
                        }
                        try
                        {
                            await RevBundleGroups.EnsureGroupAsync(group, Report, () => progress != null && !progress.IsOpen);
                        }
                        finally
                        {
                            progress?.Dispose();
                        }
                        if (progress != null)
                        {
                            await RevTask.Yield();
                        }
                        return true;
                    }
                    catch (OperationCanceledException)
                    {
                        return false;
                    }
                    catch (Exception error)
                    {
                        RevLog.Warn(error.Message, "RevGame");
                        if (ShowBudgetNotice(error))
                        {
                            return false;
                        }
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
                if (ShowBudgetNotice(error))
                {
                    return;
                }
                new GameConfirmation("更新失败", error is InvalidDataException ? error.Message : "请检查网络和目录权限。", null, "关闭");
            }
            finally
            {
                _opening = false;
                Changed?.Invoke();
            }
        }

        /// <summary>管理只允许在空闲大厅执行。原生精简包通过当前版本会话清理，编辑器继续使用独立预览目录。</summary>
        public static string Manage()
        {
            var flow = RevServices.GetRequired<GameFlow>();
            if (!RevBundleGroups.Enabled)
            {
                return RevBundleGroups.Status();
            }
            if (_opening || flow.Updates.Busy || flow.Screen != GameScreen.Home || flow.IsTransitioning)
            {
                const string message = "请返回空闲大厅后管理资源";
                new GameConfirmation("资源管理", message, null, "关闭");
                return message;
            }
            // 原生客户端的“全部下载”要明确说明会补齐整个可选范围。只修复已装内容请走版本页的本机核验。
            bool joint = !Application.isEditor || flow.Updates.Enabled;
            string explanation = joint ? "\n只检查已装内容，请使用版本更新中的资源维护。" : string.Empty;
            new GameConfirmation("资源管理", RevBundleGroups.Status() + explanation, joint ? "全部下载" : "下载与更新", "清理资源",
                () =>
                {
                    if (joint)
                    {
                        RequireAsync(null).Forget();
                        return;
                    }
                    new GameConfirmation("可选资源", "下载修复当前版本，或检查并下载新版全部可选资源。", "下载修复", "更新全部",
                        () => RequireAsync(null).Forget(), () => UpdateAsync().Forget());
                }, () =>
                {
                    if (!flow.Updates.CanClear)
                    {
                        new GameConfirmation("资源管理", "请先处理待更新或试用版本，再清理可选资源。", null, "关闭");
                        return;
                    }
                    int operation = flow.Updates.OperationId;
                    string clearText = joint ? "保留核心和回退版本，下次进入相关玩法可能需要重新下载。" : "下次进入相关玩法时需要重新下载。";
                    new GameConfirmation("清理可选资源", clearText, "确认清理", "取消", () =>
                    {
                        if (!_opening && operation == flow.Updates.OperationId && flow.Updates.CanClear &&
                            flow.Screen == GameScreen.Home && !flow.IsTransitioning)
                        {
                            if (!Application.isEditor)
                            {
                                // 不能让旧版清空入口绕过活动版、回退版和续传文件的保护。
                                flow.Updates.ClearOptional();
                                return;
                            }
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
