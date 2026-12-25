#if UNITY_EDITOR
using System;
using System.IO;
using RevGame.Core;
using RevGame.Flow;
using Revolution;

namespace RevGame.UI
{
    /// <summary>编辑器下载页与 GM 共用真实发布目录，所有网络请求由框架负责。</summary>
    public static partial class GameDownloads
    {
        /// <summary>地址固定为本项目的公共文件源，GM 不接受任意网络地址。</summary>
        private const string Source = "https://revgame-quota-yokino.pages.dev/lite/";
        /// <summary>设备模拟器按手机资源预览，普通 Game View 读 PC。</summary>
        public static string DefaultPlatform => UnityEngine.Device.Application.isMobilePlatform ? "Android" : "PC";
        /// <summary>清单请求期间拦截重复进入。</summary>
        public static bool Connecting { get; private set; }
        /// <summary>显示 GM 请求，避免面板同时开始第二个下载任务。</summary>
        public static bool CommandBusy { get; private set; }
        /// <summary>记录最近一次检查的来源与验签结果。</summary>
        private static string _catalogState;
        /// <summary>跨帧 GM 回执。</summary>
        private static string _transferState;
        /// <summary>自动中止阈值，便于重现断点续传。</summary>
        private static long _cutoff;

        /// <summary>只能在空闲大厅更换清单，防止正在游玩的章节失去资源组。</summary>
        private static bool HomeIdle()
        {
            var flow = RevServices.GetRequired<GameFlow>();
            return flow.Screen == GameScreen.Home && !flow.IsTransitioning && !_opening && !Connecting && !RevBundleGroups.Busy;
        }

        /// <summary>默认允许断网回读已验证目录。GM 显式连接时必须获得真实 HTTP 响应。</summary>
        public static string StartEditor(string platform, bool online = true)
        {
            if (!HomeIdle())
            {
                return "请在空闲大厅等待上一项操作结束";
            }
            if (platform != "PC" && platform != "Android")
            {
                return "参数只能是 PC 或 Android";
            }
            ConnectAsync(platform, online).Forget();
            return _catalogState;
        }

        /// <summary>从当前检出读取发布公钥，轮换时无需修改 C# 常量。</summary>
        private static async RevTask ConnectAsync(string platform, bool online)
        {
            Connecting = true;
            _catalogState = "读取 GitHub 清单 " + platform;
            _transferState = "";
            try
            {
                string key = File.ReadAllText("../../../tools/UnityCI/asset_public_key.txt").Trim();
                _catalogState = await RevBundleGroups.OpenPreviewAsync(Source, platform, key, online);
            }
            catch (Exception error)
            {
                _catalogState = "连接失败 " + error.Message;
                RevLog.Warn(_catalogState, "RevGame");
            }
            finally
            {
                Connecting = false;
                Changed?.Invoke();
            }
        }

        /// <summary>输出文件来源、进度和校验状态，方便区分缓存命中与重新下载。</summary>
        public static string EditorStatus()
        {
            return _catalogState + "\n" + _transferState + "\n" + RevBundleGroups.PreviewDetails();
        }

        /// <summary>在空闲大厅复用玩家的额度提示，不修改云端计数或本地缓存。</summary>
        public static string PreviewBudgetNotice()
        {
            if (!HomeIdle() || CommandBusy)
            {
                return "请在空闲大厅等待下载结束";
            }
            ShowBudgetNotice(new IOException("资源下载失败 preview HTTP=401"));
            return "已显示分包额度提示，关闭即可退出";
        }

        /// <summary>只接受清单中存在的组，空白或拼写错误不能触发全部下载。</summary>
        public static string EditorCommand(string operation, string group = "", int cutoffKB = 0)
        {
            if (operation == "cancel")
            {
                RevBundleGroups.AbortPreview();
                return "已请求取消，等待下载器空闲";
            }
            if (!HomeIdle() || RevBundleGroups.PreviewPlatform == null)
            {
                return "请在空闲大厅执行 资源/连接分包 PC 或 Android";
            }
            if (operation == "exit" || operation == "clear")
            {
                RevBundleGroups.LeavePreview(operation == "clear");
                _catalogState = operation == "clear" ? "已清理当前平台预览目录" : "已退出，保留缓存";
                _transferState = "";
                Changed?.Invoke();
                return _catalogState;
            }
            if (operation == "update")
            {
                UpdateAsync().Forget();
                return "正在检查新版签名目录";
            }
            string key = group == "All" ? null : group;
            if (group.Length == 0 || RevBundleGroups.TotalBytes(key) == 0)
            {
                return "当前签名目录没有该组，请查看 资源/下载详情";
            }
            if (operation == "remove")
            {
                string result = RevBundleGroups.ClearPreviewGroup(key);
                Changed?.Invoke();
                return result;
            }
            if (operation == "damage")
            {
                return RevBundleGroups.DamagePreview(key);
            }
            if (operation != "download" || cutoffKB < 0)
            {
                return "下载参数无效";
            }
            _cutoff = cutoffKB * 1024L;
            RunGroupAsync(key).Forget();
            return _transferState;
        }

        /// <summary>与真实面板共用校验及下载，只有到达指定测试阈值才主动中断。</summary>
        private static async RevTask RunGroupAsync(string key)
        {
            string title = key ?? "All";
            _transferState = title + " 正在校验缓存";
            CommandBusy = true;
            Changed?.Invoke();
            long received = 0;
            int last = -1;
            try
            {
                await RevBundleGroups.EnsureGroupAsync(key, (done, total) =>
                {
                    received = done;
                    int percent = (int)(done * 100 / Math.Max(1, total));
                    if (percent != last)
                    {
                        last = percent;
                        _transferState = $"{title} {percent}% {done}/{total}";
                    }
                }, () => _cutoff > 0 && received >= _cutoff);
                _transferState = title + " 全部文件 SHA-256 校验通过";
            }
            catch (OperationCanceledException)
            {
                _transferState = title + " 已中止，重复下载可复用已完成文件";
            }
            catch (Exception error)
            {
                _transferState = title + " 失败 " + error.Message;
            }
            finally
            {
                CommandBusy = false;
                Changed?.Invoke();
            }
        }
    }
}
#endif
