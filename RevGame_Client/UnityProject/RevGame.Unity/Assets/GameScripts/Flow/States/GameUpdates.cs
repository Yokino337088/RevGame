using System;
using System.IO;
using System.Text;
using RevGame.Core;
using Revolution;
using UnityEngine;

namespace RevGame.Flow
{
    /// <summary>
    /// 当前 GameFlow 唯一拥有的版本管理器。用户界面与 GM 走同一入口，下载只在空闲大厅进行。
    /// 更新资料来自签过名的版本目录。本轮下载完成不改正在运行的逻辑，下一次成功进入大厅再确认。
    /// </summary>
    public sealed partial class GameUpdates : IDisposable
    {
        /// <summary>线上清单只允许这一个可信仓库，实际文件必须绑定完整提交号。</summary>
        private const string Origin = "https://raw.githubusercontent.com/Yokino337088/RevGame/";
        /// <summary>创建自己的流程。关闭或过场时终止未完成的请求。</summary>
        private readonly GameFlow _owner;
        /// <summary>启动时完成本地恢复的联合下载器，缺少基线时保持空。</summary>
        private RevPatchDelivery _delivery;
        /// <summary>只在启动、确认和预览切换时刷新，避免按进度重复深拷贝整个方法表。</summary>
        private RevPatchRelease _installed;
        /// <summary>同一基础包内宿主摘要不变。</summary>
        private RevPatchRelease _baseline;
        /// <summary>仅持有最新检查得到的显示副本，不能用它构造下载请求。</summary>
        private RevPatchRelease _target;
        /// <summary>只有最近一次成功检查的方案可供用户下载，不能从 UI 重建请求。</summary>
        private RevPatchUpdate _plan;
        /// <summary>关闭面板或手动取消后折返同步触发点，等待框架收回网络句柄。</summary>
        private bool _cancel;
        /// <summary>宿主释放后拒绝回调、提示和状态写入。</summary>
        private bool _disposed;
        /// <summary>手动检查结果、进度和可恢复错误的简短描述。</summary>
        private string _message = "点击检查更新，比较游戏逻辑和资源版本。";
        /// <summary>仅当百分比发生变化才刷新显示，避免每收到一段数据就重建文字。</summary>
        private int _lastPercent = -1;
        /// <summary>界面打开后订阅，隐藏和销毁时退订。不会自动开始下载。</summary>
        public event Action Changed;

        /// <summary>有完整内置身份和公钥才可以联网。未接入的普通编辑器仍可使用独立分包预览。</summary>
        public bool Enabled => _delivery != null;
        /// <summary>从接单到 finally 释放保持独占，禁止把网络请求或缓存清理带入一场战斗。</summary>
        public bool Busy
        {
            get;
            private set;
        }
        /// <summary>每次重新检查、下载或安排版本操作都改变序号，用来拒绝旧弹窗确认新方案。</summary>
        public int OperationId
        {
            get;
            private set;
        }
        /// <summary>只有本机签发并在安全点主动启用的即时预览需要玩家确认，不随第一次返回大厅自动保留。</summary>
        public bool LiveTrial
        {
            get;
            private set;
        }
        /// <summary>有整版等待重启，玩家仍可取消这次更新。</summary>
        public bool Pending => _delivery?.Pending == true;
        /// <summary>只有上一个版本仍有有效引用时才提供回退按钮。</summary>
        public bool CanRollback => !Busy && _delivery?.CanRollback == true;
        /// <summary>是否可以恢复到 APK 或 Windows 程序内置的代码与资源。</summary>
        public bool CanRestore => Enabled && !_delivery.IsBuiltin && !Busy && !Pending && !_delivery.IsTrial;
        /// <summary>是否持有可下载的检查结果，包括无需网络传输、只需切换版本的情况。</summary>
        public bool CanDownload => _plan?.Available == true && CanMaintain;
        /// <summary>只有精简包能卸下可选内容。联合目录必须由持有回退记录的更新会话负责清理。</summary>
        public bool CanClear => RevBundleGroups.Enabled && !Busy && !Pending &&
            (Application.isEditor || _delivery?.IsTrial == false);
        /// <summary>仅提供纯文本，不让远端说明成为 Unity 富文本标签。</summary>
        public string Message => Plain(_message);
        /// <summary>保留最近的本机提交记录，供设置页查看更新与自动恢复原因。</summary>
        public string History => string.IsNullOrEmpty(_delivery?.History) ? "暂无更新记录。" : Plain(_delivery.History);
        /// <summary>四项都来自这次已验签的计划。核心与已安装玩法分开，未安装组不会计入下载量。</summary>
        public string Sizes => _plan == null || !_plan.Available ? string.Empty :
            Breakdown(_plan.CoreBytes, _plan.InstalledBytes, _plan.CodeBytes, _plan.TotalBytes);
        /// <summary>实际客户端版本和宿主短摘要。后者能区分产品版本没有提升但接口不再兼容的包。</summary>
        public string Host => Enabled ? Application.version + "  ·  " + Short(_baseline.host) + "  ·  " +
            (_baseline.channel == "preview" ? "测试版" : "正式版") : Application.version + "  ·  内置";
        /// <summary>当前和将要安装的代码指纹；相同则不重复展示箭头。</summary>
        public string Logic => Versions(_installed?.codeVersion, _plan != null ? _target?.codeVersion : null);
        /// <summary>当前和即将使用的资源指纹，可在纯代码更新时确认资源没有变化。</summary>
        public string Resources => Versions(_installed?.resourceVersion, _plan != null ? _target?.resourceVersion : null);

        /// <summary>一个流程只构造一份，界面关闭不会丢失已验证的更新方案。</summary>
        internal GameUpdates(GameFlow owner)
        {
            _owner = owner;
        }

        /// <summary>只有本机持有当前安装和渠道的版本记录，才需要在资源策略建立前恢复。</summary>
        internal static bool RequiresLocalRestore => RevPatchPlayer.RequiresLocalRestore();

        /// <summary>仅在真正启用了外部版本时提供恢复内置按钮，避免引导首次安装玩家反复重启。</summary>
        internal bool UsingExternal => _delivery != null && !_delivery.IsBuiltin;

        /// <summary>记录真实启动路径。GM 与自动化可区分正常内置启动、冷恢复和更新不可用的离线启动。</summary>
        internal string StartupMode { get; private set; } = "offline";

        /// <summary>保存本次启动的首个异常，后面手动检查或再次失败都不能冲掉最早的排错线索。</summary>
        internal string StartupError { get; private set; } = string.Empty;

        /// <summary>启动界面和设置页使用同一条可复制的原因。只取原始类型和消息，完整调用栈留在本机日志。</summary>
        internal static string DescribeFailure(string stage, Exception error)
        {
            Exception cause = error.GetBaseException();
            return Plain(stage + " · " + cause.GetType().Name + " · " + cause.Message);
        }

        /// <summary>冷恢复失败后，即使随后成功登记了内置分包，也在本次版本说明里保留原始异常。</summary>
        internal void RecordStartupError(string stage, Exception error)
        {
            if (string.IsNullOrEmpty(StartupError))
            {
                StartupError = DescribeFailure(stage, error);
            }
            _message = "已沿用内置版。" + StartupError;
        }

        /// <summary>委托先进入宿主的真实方法，再直接调用生成桥。IL2CPP 不必靠空委托间接触发类型初始化。</summary>
        private static void RegisterBuiltinRules()
        {
            RevPatchCatalog.RegisterAll();
        }

        /// <summary>编辑器使用独立分包预览，网页沿用 Pages。两个入口都不检查线上版本。</summary>
        internal void InitializeOffline()
        {
            RegisterBuiltinRules();
            _message = "编辑态与网页不使用原生更新。请使用带更新基线的电脑或安卓客户端。";
        }

        /// <summary>启动宿主只负责传递会话的所有权，不能借此调用检查、下载或切换接口。</summary>
        internal sealed class LocalStartup
        {
            /// <summary>本机恢复成功后只交给一个 GameFlow。</summary>
            private RevPatchDelivery _prepared;

            /// <summary>把已经准备好的本机版本临时交给启动流程保管。</summary>
            internal LocalStartup(RevPatchDelivery prepared)
            {
                _prepared = prepared;
            }

            /// <summary>只允许转交一次，避免多个 UI 共享可重复安装的凭据。</summary>
            internal void Attach(GameUpdates owner)
            {
                owner.AttachLocal(_prepared);
                _prepared = null;
            }
        }

        /// <summary>
        /// 内置首屏先取得真实 Loading，再做离线转码、分包和设置页登记。已冷恢复的会话无需重复准备。
        /// 设置页不能用时仍允许加载随包内容。退出取消必须交给上层，不能误判成离线降级后继续进大厅。
        /// </summary>
        internal async RevTask PrepareAfterCoverAsync(Action<float> progress, RevCancellationToken token)
        {
            if (_delivery != null || StartupMode != "offline" ||
                (Application.platform != RuntimePlatform.Android && Application.platform != RuntimePlatform.WindowsPlayer))
            {
                return;
            }
            try
            {
                var prepared = await PrepareLocalAsync(false, token, progress, installedOnly: true);
                token.ThrowIfCancelled();
                prepared.Attach(this);
                StartupMode = "builtin";
            }
            catch (Exception error) when (!token.IsCancelled && !_disposed)
            {
                StartupMode = "fallback";
                RecordStartupError("内置更新登记", error);
                RevLog.Warn("内置 Loading 已就绪，更新登记失败，继续加载本地内容。" + error, "RevGame");
            }
        }

        /// <summary>只向首包和本机目录读取数据。只登记内置版时，框架会拒绝在已打开的首屏上切换版本。</summary>
        internal static async RevTask<LocalStartup> PrepareLocalAsync(bool rescue, RevCancellationToken token,
            Action<float> progress = null, bool installedOnly = false)
        {
            string platform = Application.platform == RuntimePlatform.Android ? "Android" : "PC";
#if REV_AUTOMATION
            const string channel = "preview";
#else
            const string channel = "release";
#endif
            var prepared = await RevPatchPlayer.PrepareLocalAsync(RegisterBuiltinRules,
                Origin + $"game-assets/{platform}/updates/v2/{channel}/latest.json",
                Origin + "{commit}/" + platform + "/patches/", rescue, progress, token, installedOnly);
            return new LocalStartup(prepared);
        }

        /// <summary>宿主把本地会话交给唯一的业务流程。设置窗口只借用它，不能导致重复装配。</summary>
        private void AttachLocal(RevPatchDelivery delivery)
        {
            if (_delivery != null || _disposed)
            {
                throw new InvalidOperationException("更新会话已经装配或退出");
            }
            // 快照都准备好再公布会话，设置页不能拿到一半的版本数据。
            if (delivery == null)
            {
                throw new ArgumentNullException(nameof(delivery));
            }
            _installed = delivery.Current;
            _baseline = delivery.Builtin;
            _delivery = delivery;
            StartupMode = "restore";
            LiveTrial = delivery.IsPreviewTrial;
            if (LiveTrial)
            {
                _message = "本次是局域网试用版本。确认后保留，未确认退出将回退。";
            }
            if (!string.IsNullOrEmpty(delivery.LastError))
            {
                _message = delivery.LastError;
            }
        }

        /// <summary>只有首次可用菜单成功交付后才结束启动试用，失败保留中断记录供下次恢复。</summary>
        internal void ConfirmMenu()
        {
            if (_disposed || LiveTrial || _delivery?.IsTrial != true || _owner.Screen != GameScreen.Home || !_owner.MenuReady)
            {
                return;
            }
            try
            {
                _installed = _delivery.Current;
                _maintenance = ResourceWork.None;
                _job = _delivery.IsPreviewTrial ? "preview-confirm" : "confirm";
                _delivery.ConfirmReady();
                _outcome = "completed";
                _message = "已启用新版本。";
            }
            catch (Exception error)
            {
                _outcome = "failed";
                _message = "无法保存版本确认，下次启动将恢复上个版本。";
                RevLog.Warn(error.Message, "RevPatch");
            }
            Changed?.Invoke();
        }

        /// <summary>由玩家明确确认刚刚看到的即时预览。保存失败仍留在试用状态，可以再次确认。</summary>
        public string ConfirmPreview()
        {
            if (!LiveTrial || !Available())
            {
                return "请在空闲大厅确认本次预览。";
            }
            ++OperationId;
            LiveTrial = false;
            ConfirmMenu();
            LiveTrial = _delivery.IsTrial;
            Changed?.Invoke();
            return Status();
        }

        /// <summary>设置弹层本身也会阻塞一般操作，因此单独核对大厅、场景、剧情和另一个下载任务。</summary>
        private bool Ready => !_disposed && _owner.Screen == GameScreen.Home && !_owner.IsTransitioning &&
            _owner.MenuReady && !_owner.IsStoryPlaying && !_owner.IsGalPlaying;

        /// <summary>统一拒绝重复提交，正在收尾时也必须等到上一个请求真正完成。</summary>
        private bool Available()
        {
            return Ready && Enabled && !Busy && !RevBundleGroups.Busy && !UI.GameDownloads.Managing;
        }

        /// <summary>只有主动点击或 GM 请求才会获取 GitHub 指针。再次检查会废弃旧方案。</summary>
        public string Check()
        {
            return Begin(false);
        }

        /// <summary>下载仅能消费本次检查保存的原对象。下载后的提示明确需要重启。</summary>
        public string Download()
        {
            return Begin(true);
        }

        /// <summary>先检查资格再同步占用本轮操作，接单和完成通过不同状态呈现。</summary>
        private string Begin(bool download)
        {
            if (LiveTrial)
            {
                return "请先确认预览，或重新打开游戏放弃预览。";
            }
            if (!Available() || Pending || _delivery.IsTrial)
            {
                return Refuse();
            }
            if (download && !CanDownload)
            {
                return "请先检查更新并核对下载量。";
            }
            StartRequest(download ? "download" : "check");
            if (!download)
            {
                DropPlan();
            }
            else
            {
                ForgetCacheStats();
            }
            _message = download ? "正在准备下载…" : "正在检查游戏逻辑和资源…";
            ExecuteAsync(download).Forget();
            Changed?.Invoke();
            return Status();
        }

        /// <summary>持有方案、取消信号与进度直到下载器退出。任何非成功结果都不发布待启用指针。</summary>
        private async RevTask ExecuteAsync(bool download)
        {
            try
            {
                bool Stop() => _cancel || !Ready;
                if (download)
                {
                    await _delivery.DownloadAsync(_plan, Progress, Stop);
                    _outcome = "pending";
                    _message = "更新就绪，请退出并重新打开游戏。";
                }
                else
                {
                    var plan = await _delivery.CheckAsync(Stop);
                    if (Stop())
                    {
                        throw new OperationCanceledException();
                    }
                    _target = plan.Target;
                    _plan = plan;
                    _outcome = plan.Available ? "available" : "current";
                    _message = plan.Available ? UpdateSummary() : "已是最新版本。";
                }
            }
            catch (OperationCanceledException)
            {
                _outcome = "cancelled";
                _message = download ? "下载已取消，已完成的文件和有效断点会保留。" : "已取消检查，当前版本没有改变。";
            }
            catch (Exception error)
            {
                DropPlan();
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

        /// <summary>进度数字只反映文件传输，确认整版可用前不显示更新成功。</summary>
        private void Progress(long done, long total)
        {
            int percent = total <= 0 ? 100 : Mathf.Clamp((int)(100d * done / total), 0, 100);
            if (_disposed || _cancel || percent == _lastPercent)
            {
                return;
            }
            _lastPercent = percent;
            string text = percent == 100 ? "正在核对文件，请稍候…" : $"正在下载  {percent}%    {Bytes(done)} / {Bytes(total)}";
            SetProgressMessage(text);
            Changed?.Invoke();
        }

        /// <summary>取消正在进行的任务，不删除已下载内容，也不撤销已提交的历史版本。</summary>
        public string Cancel()
        {
            if (Busy && !_finishing)
            {
                _cancel = true;
                SetProgressMessage("正在停止，请等待本次操作结束…");
                Changed?.Invoke();
            }
            return Status();
        }

        /// <summary>撤销尚未重启的版本，当前游戏仍使用已确认的版本。</summary>
        public string CancelPending()
        {
            return Schedule("discard", () => _delivery.CancelPending(), "已取消待启用版本。");
        }

        /// <summary>退回之前成功运行过的整体版本，防重放批次不会降低。</summary>
        public string Rollback()
        {
            return Schedule("rollback", () => _delivery.Rollback(), "已安排回退，重启游戏后生效。");
        }

        /// <summary>切换到安装包自带规则和资源，保留玩家存档。</summary>
        public string RestoreBuiltin()
        {
            return Schedule("builtin", () => _delivery.RestoreBuiltin(), "已安排恢复内置版本，重启游戏后生效。");
        }

        /// <summary>不同恢复选择共用安全门禁和错误呈现，不允许在战斗中切换版本。</summary>
        private string Schedule(string action, Action change, string success)
        {
            if (!Available())
            {
                return Refuse();
            }
            try
            {
                ++OperationId;
                _job = action;
                _maintenance = ResourceWork.None;
                change();
                DropPlan();
                ForgetCacheStats();
                _outcome = Pending ? "pending" : "completed";
                _message = success;
            }
            catch (Exception error)
            {
                _outcome = "failed";
                _message = Explain(error);
            }
            Changed?.Invoke();
            return Status();
        }

        /// <summary>拒绝并发时保留原任务进度。空闲时把缺少的条件显示在当前页。</summary>
        private string Refuse()
        {
            if (!Enabled || Busy || _disposed)
            {
                return Status();
            }
            _maintenance = ResourceWork.None;
            _message = Pending ? "已安排更新，请重启游戏或取消本次更新。" :
                _delivery.IsTrial ? "试用版本尚未确认，请先确认或重新打开游戏。" : "请在空闲大厅操作，等待其它下载结束。";
            _maintenanceNote = _message;
            Changed?.Invoke();
            return Status();
        }

        /// <summary>不把服务器 URL、签名正文和原始系统异常直接交给玩家。</summary>
        private static string Explain(Exception error)
        {
            if (UI.GameDownloads.IsBudgetDenied(error))
            {
                return "本月资源下载额度不足，已安装版本可以继续使用。";
            }
            if (error is IOException && error.Message.EndsWith(" HTTP=410", StringComparison.Ordinal))
            {
                return "本次资源暂时无法下载，请稍后重新检查。当前版本仍可使用。";
            }
            if (error is FormatException || error is System.Security.Cryptography.CryptographicException)
            {
                return "更新清单或签名不可用，请稍后重试。已安装的版本不会被替换。";
            }
            if (error is InvalidDataException || error is InvalidOperationException)
            {
                return error.Message;
            }
            if (error is UnauthorizedAccessException)
            {
                return "无法写入更新目录，请检查目录权限。";
            }
            if (error is IOException && error.Message.Contains("重新检查"))
            {
                return "本地文件发生变化，请重新检查并确认需要下载的大小。";
            }
            return "更新未完成，请检查网络和剩余空间后重试。";
        }

        /// <summary>显示当前操作、真实缺失字节和终态，跨帧指令应等 busy=False 后再读 outcome。</summary>
        public string Status()
        {
            return $"enabled={Enabled} operation={OperationId} livePreview={LiveTrial} busy={Busy} pending={Pending} trial={_delivery?.IsTrial == true} canDownload={CanDownload} " +
                $"job={_job} outcome={_outcome} startup={StartupMode} 客户端={Host} 逻辑={Logic} 资源={Resources} {StatusDetails()}" +
                (string.IsNullOrEmpty(StartupError) ? string.Empty : "\n启动诊断 " + StartupError);
        }

        /// <summary>只对已注册的本地方法列出签名、执行路径和单文件大小。</summary>
        public string List()
        {
            if (!Enabled)
            {
                return RevPatch.Status();
            }
            var result = new StringBuilder();
            foreach (var file in _installed.files)
            {
                result.Append(RevPatch.Details(file.id)).Append(' ').Append(file.size).AppendLine(" B");
            }
            return result.ToString();
        }

        /// <summary>给活动版和远端显示独立指纹，省去相同版本的重复文字。</summary>
        private static string Versions(string local, string remote)
        {
            return string.IsNullOrEmpty(local) ? "内置" : Short(local) +
                (string.IsNullOrEmpty(remote) || remote == local ? string.Empty : "  →  " + Short(remote));
        }

        /// <summary>界面留八位供辨认，实际匹配始终使用完整摘要。</summary>
        private static string Short(string value)
        {
            return value.Substring(0, 8);
        }

        /// <summary>界面按十进制显示大小，小补丁不舍入成零，未知统计量不冒充没有文件。</summary>
        private static string Bytes(long value)
        {
            if (value < 0)
            {
                return "—";
            }
            return value < 1000 ? value + " B" : value < 1000000 ? $"{value / 1000d:F1} KB" :
                value < 1000000000 ? $"{value / 1000000d:F2} MB" : $"{value / 1000000000d:F2} GB";
        }

        /// <summary>更新说明和历史按纯文本展示，禁止注入富文本样式。</summary>
        private static string Plain(string text)
        {
            return (text ?? string.Empty).Replace('<', '〈').Replace('>', '〉');
        }

        /// <summary>停止本实例的工作。后续异步回执只释放它自己的对象。</summary>
        public void Dispose()
        {
            _disposed = true;
            _cancel = true;
            Changed = null;
        }
    }
}
