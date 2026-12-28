#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Net;
using System.Net.Sockets;
using Revolution;

namespace RevGame.Flow
{
    /// <summary>开发预览只接收独立密钥签发的本机或局域网版本，正式客户端不提供预览命令。</summary>
    public sealed partial class GameUpdates
    {
        /// <summary>在空闲大厅一键检查、下载并试用当前电脑上的规则。用户重新查看效果后才能确认保留。</summary>
        public string QuickPreview(string address, int port)
        {
            if (!Enabled || !_delivery.PreviewEnabled)
            {
                return "请在带独立预览公钥的 PC 或 Android 测试包执行。";
            }
            if (!Available() || Pending || _delivery.IsTrial || _owner.IsGameplayBlocked)
            {
                return "请先关闭设置、结束下载并处理上一次预览，回到空闲大厅。";
            }
            if (_installed.resourceVersion != _baseline.resourceVersion)
            {
                return "局域网只预览内置资源对应的逻辑。请恢复内置版本后重启。";
            }
            if (!IPAddress.TryParse(address, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork ||
                ip.ToString() != address || port < 1 || port > 65535 || port == 80)
            {
                return "请使用电脑的局域网 IPv4 和非 80 端口，例如 192.168.1.20 8765。";
            }
            // Host 和端口经过规范化，框架随后还会限制地址所属网段并核对所有文件同源。
            string index = $"http://{address}:{port}/{_baseline.platform}/updates/preview/latest.json";
            StartRequest("preview");
            DropPlan();
            _message = "正在检查签名预览版本…";
            PreviewAsync(index).Forget();
            Changed?.Invoke();
            return Status();
        }

        /// <summary>下载期间随时可取消。进入安全点后只换整版逻辑，原菜单与资源依赖继续由当前宿主管理。</summary>
        private async RevTask PreviewAsync(string index)
        {
            try
            {
                // 不用 IsGameplayBlocked 检查自己持有的更新锁，另外核对菜单、过场、剧情和可选资源锁。
                bool Safe() => !_cancel && Ready && !_owner.IsAudioSettingsVisible && !UI.GameDownloads.Managing && !RevBundleGroups.Busy;
                bool Stop() => !Safe();
                var update = await _delivery.CheckPreviewAsync(index, Stop);
                if (!update.Available)
                {
                    _outcome = "current";
                    _message = "局域网和当前规则内容相同。";
                    return;
                }
                await _delivery.DownloadAsync(update, Progress, Stop);
                await _delivery.ActivatePreviewAsync(Safe);
                LiveTrial = true;
                _installed = _delivery.Current;
                _outcome = "trial";
                _message = "预览已启用。重新打开界面或新开一局查看效果，确认预览后保留，未确认退出将回退。";
            }
            catch (OperationCanceledException)
            {
                _outcome = Pending ? "pending" : "cancelled";
                _message = Pending ? "预览已下载，未切换。可取消待更新或重启试用。" : "已取消本次预览。";
            }
            catch (Exception error)
            {
                _outcome = "failed";
                _message = Explain(error);
                RevLog.Warn(error.Message, "RevPatch");
            }
            finally
            {
                Busy = false;
                if (!_disposed)
                {
                    Changed?.Invoke();
                }
            }
        }
    }
}
#endif
