using System;
using System.Collections.Generic;
using System.IO;

namespace Revolution
{
    /// <summary>
    /// 一次游戏启动持有一个更新会话。宿主先注册方法、准备离线资源并配置 RevBundleGroups，再初始化本会话。
    /// 网络下载只产生候选，冷启动在第一份业务数据读取前应用。进入可用大厅后由宿主明确确认。
    /// </summary>
    public sealed partial class RevPatchDelivery
    {
        /// <summary>当前程序内置的签名公钥、平台与方法表，不允许从网络重配。</summary>
        private readonly RevPatchTrust _trust;
        /// <summary>会话独占的磁盘存储。逻辑与资源复用同一份完整清单作为生效指针。</summary>
        private readonly RevPatchStore _store;
        /// <summary>最后一次成功保存的事务状态，修改时先复制，落盘后再替换。</summary>
        private RevPatchJournal _journal = RevPatchStore.Empty();
        /// <summary>本轮真正执行的版本，可能是尚未到达大厅的新版本。</summary>
        private RevPatchRelease _current;
        /// <summary>只能提交最近一次检查产生的计划，拒绝跨会话或已过期的对象。</summary>
        private RevPatchUpdate _checked;
        /// <summary>每次启动只允许恢复一次，防止业务资源读取中途重新挂载。</summary>
        private bool _initialized;

        /// <summary>是否正在检查、下载或恢复版本。服务只允许主线程串行提交操作。</summary>
        public bool Busy
        {
            get;
            private set;
        }
        /// <summary>磁盘有待启用的完整版本，当前游戏尚未切换。</summary>
        public bool Pending => !string.IsNullOrEmpty(_journal.pending);
        /// <summary>版本已启用，正在等待大厅就绪确认。此时不能再更新或回滚。</summary>
        public bool IsTrial => !string.IsNullOrEmpty(_journal.trial);
        /// <summary>试运行记录带有签发来源。冷启动接手的局域网预览同样要等开发者主动确认。</summary>
        public bool IsPreviewTrial => IsTrial && _journal.trial[0] == 'p';
        /// <summary>存在经过确认的上一版，且没有正在进行的事务。</summary>
        public bool CanRollback => _initialized && !Busy && !IsTrial && !Pending && !string.IsNullOrEmpty(_journal.previous);
        /// <summary>当前使用随包版本，无需读取外部签名目录。</summary>
        public bool IsBuiltin => ReferenceEquals(_current, _trust.Builtin);
        /// <summary>测试渠道具有独立预览公钥时才允许请求局域网地址。</summary>
        public bool PreviewEnabled => _trust.PreviewEnabled;
        /// <summary>可用于设置页展示的当前运行版快照，不要将其用作下一次安装的输入。</summary>
        public RevPatchRelease Current => _current.Snapshot();
        /// <summary>可信基础包快照，展示当前版本与原版的差别时使用。</summary>
        public RevPatchRelease Builtin => _trust.Builtin.Snapshot();
        /// <summary>最近的检查点和回退记录，第一行为最近一次已保存的操作。</summary>
        public string History => _journal.history ?? string.Empty;
        /// <summary>最近一次操作或恢复的失败原因。取消由调用者处理，不作为损坏记录。</summary>
        public string LastError
        {
            get;
            private set;
        } = string.Empty;

        /// <summary>复制宿主参数并核对已注册的方法。此时不联网，不挂载任何磁盘内容。</summary>
        public RevPatchDelivery(RevPatchDeliveryConfig config)
        {
            _trust = new RevPatchTrust(config);
            _store = new RevPatchStore(config.CacheRoot, _trust);
            _current = _trust.Builtin;
        }

        /// <summary>
        /// 只使用内置包和已经下载的本机文件。若上一轮试运行在确认前中断，直接恢复已确认版本。
        /// 磁盘记录损坏时保留错误供设置页诊断，基础包仍能离线启动。
        /// 宿主主动取消时，先等本轮读写结束，再将试运行还原为待启用，允许重新初始化。
        /// </summary>
        public RevTask InitializeAsync(Func<bool> cancel = null)
        {
            return InitializeLocalAsync(false, cancel);
        }

        /// <summary>
        /// 首屏已按内置版本打开时只接入后续手动更新。即使探测后磁盘上出现新指针，也不能在这里试装、回滚或写盘。
        /// </summary>
        internal void AttachInstalled()
        {
            if (_initialized || Busy || RevBundleGroups.Busy)
            {
                throw new InvalidOperationException("内置更新会话只能登记一次");
            }
            var current = _store.Load();
            if (current.active != RevPatchStore.BuiltinKey || !string.IsNullOrEmpty(current.pending) || !string.IsNullOrEmpty(current.trial))
            {
                throw new InvalidOperationException("本地记录需要冷启动恢复，已保持当前内置版本");
            }
            _journal = current;
            _initialized = true;
        }

        /// <summary>只读本机签名目录。玩家从独立引导页请求救援时，在装配任何 AB 之前放弃候选并保留批次下限。</summary>
        public async RevTask InitializeLocalAsync(bool rescue, Func<bool> cancel = null)
        {
            if (_initialized || Busy || RevBundleGroups.Busy)
            {
                throw new InvalidOperationException("补丁恢复只能在初始化阶段独占执行一次");
            }
            RevPatchTransfer.CheckCancel(cancel);
            Busy = true;
            bool cancelled = false;
            try
            {
                _journal = _store.Load();
                if (rescue)
                {
                    // 即使正式大厅自身损坏，也不需要加载大厅或访问远端才能回到内置版本。
                    var saved = _journal.Copy();
                    if (IsTrial)
                    {
                        saved.rejected = saved.trial;
                    }
                    if (saved.active != RevPatchStore.BuiltinKey)
                    {
                        saved.previous = saved.active;
                    }
                    saved.pending = null;
                    saved.trial = null;
                    saved.active = RevPatchStore.BuiltinKey;
                    ActivateBuiltin();
                    Commit(saved, "玩家从启动页恢复内置资源和规则");
                    return;
                }
                if (IsTrial)
                {
                    RejectTrial("上次试运行未到达大厅，已撤销待确认版本");
                }
                if (Pending)
                {
                    BeginTrial();
                    try
                    {
                        await MountAsync(_journal.trial, cancel);
                        return;
                    }
                    catch (Exception exception) when (!(exception is OperationCanceledException))
                    {
                        RejectTrial("候选版本未启用，正在恢复原版。原因为 " + exception.Message);
                    }
                }
                await RestoreActiveAsync(cancel);
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
                ActivateBuiltin();
                if (IsTrial)
                {
                    // 有明确取消信号才保留候选。未经过这里的异常退出仍按试运行失败处理。
                    var next = _journal.Copy();
                    next.pending = next.trial;
                    next.trial = null;
                    Commit(next, "启动取消，保留待启用版本");
                }
                throw;
            }
            catch (Exception exception)
            {
                // 目录或指针本身不可用。即使写入也失败，仍不能留下试运行逻辑与基础资源的混合状态。
                ActivateBuiltin();
                _journal = RevPatchStore.Empty();
                LastError = "已使用内置版本，补丁启动记录不可用。" + exception.Message;
            }
            finally
            {
                Busy = false;
                _initialized = !cancelled;
            }
        }

        /// <summary>先保护上次正常版本，再写试运行标志。写失败时还没有任何新代码生效。</summary>
        private void BeginTrial()
        {
            var next = _journal.Copy();
            next.trial = next.pending;
            next.pending = null;
            Commit(next, "准备试运行 " + ShortKey(next.trial));
        }

        /// <summary>撤销中断或校验失败的试运行，不降低防重放批次，也不丢弃原来的正常版本。</summary>
        private void RejectTrial(string reason)
        {
            var next = _journal.Copy();
            next.rejected = next.trial;
            next.trial = null;
            Commit(next, "放弃试运行 " + ShortKey(next.rejected));
            LastError = reason;
        }

        /// <summary>正常版也可能被清理或损坏。依次尝试上一版和内置版，任何失败都不会把两套文件混起来。</summary>
        private async RevTask RestoreActiveAsync(Func<bool> cancel)
        {
            try
            {
                await MountAsync(_journal.active, cancel);
                return;
            }
            catch (Exception exception) when (!(exception is OperationCanceledException))
            {
                LastError = "当前补丁已失效，尝试恢复上一版。" + exception.Message;
            }
            var next = _journal.Copy();
            next.rejected = next.active;
            next.active = next.previous;
            next.previous = null;
            if (string.IsNullOrEmpty(next.active) || next.active == next.rejected)
            {
                next.active = RevPatchStore.BuiltinKey;
            }
            try
            {
                await MountAsync(next.active, cancel);
            }
            catch (Exception exception) when (!(exception is OperationCanceledException))
            {
                ActivateBuiltin();
                next.active = RevPatchStore.BuiltinKey;
                LastError += " 上一版也不可用，已恢复内置。" + exception.Message;
            }
            Commit(next, "自动恢复 " + ShortKey(next.active));
        }

        /// <summary>只在启动期执行。先验证全部程序，再一次挂载资源，最后发布已经准备完成的不可变方法表。</summary>
        private async RevTask MountAsync(string key, Func<bool> cancel)
        {
            RevPatchTransfer.CheckCancel(cancel);
            if (key == RevPatchStore.BuiltinKey)
            {
                ActivateBuiltin();
                return;
            }
            RevPatchDocument document = null;
            RevPatchSet set = null;
            await RevPatchStore.Background(() =>
            {
                document = _store.Open(key);
                set = Prepare(document.Release);
            });
            RevPatchTransfer.CheckCancel(cancel);
            var release = document.Release;
            if (release.resourceVersion == _trust.Builtin.resourceVersion)
            {
                RevBundleGroups.RestoreBuiltin();
            }
            else
            {
                await RevBundleGroups.MountUpdateAsync(release.resources, release.resourceVersion);
                RevPatchTransfer.CheckCancel(cancel);
            }
            // Activate 仅发布已准备好的集合，无需再读磁盘或解析远端字节。
            RevPatch.Activate(set);
            _current = release;
        }

        /// <summary>按目录逐个复核文件名、字节、方法 ID 和签名。全部通过之前，不允许切换任何运行中的方法。</summary>
        private RevPatchSet Prepare(RevPatchRelease release)
        {
            var files = new List<byte[]>();
            foreach (var file in _store.Changes(release))
            {
                byte[] bytes = _store.ReadPatch(file);
                if (bytes == null || RevPatch.ReadId(bytes) != file.id)
                {
                    throw new InvalidDataException("补丁损坏或方法标识不符 " + file.id);
                }
                files.Add(bytes);
            }
            var set = RevPatch.Prepare(files);
            if (set.Count != files.Count || RevPatch.Contract != release.contract)
            {
                throw new InvalidDataException("补丁方法集合与当前运行程序不兼容");
            }
            foreach (var file in _store.Changes(release))
            {
                if (set.Signature(file.id) != file.signature)
                {
                    throw new InvalidDataException("补丁方法签名不符 " + file.id);
                }
            }
            return set;
        }

        /// <summary>清空补丁表和覆盖资源路由，保留原始文件，允许玩家随后重新检查更新。</summary>
        private void ActivateBuiltin()
        {
            RevBundleGroups.RestoreBuiltin();
            RevPatch.Reset();
            _current = _trust.Builtin;
        }

        /// <summary>宿主确认首屏、存档与服务已可用后调用。未试运行时可安全重复调用。</summary>
        public void ConfirmReady()
        {
            if (!IsTrial)
            {
                return;
            }
            if (!_initialized || Busy)
            {
                throw new InvalidOperationException("补丁尚在启用，不能提前确认");
            }
            var next = _journal.Copy();
            next.previous = next.active;
            next.active = next.trial;
            next.trial = null;
            Commit(next, "确认版本 " + Version(_current));
        }

        /// <summary>只排队上一次已确认版本。当前会话使用原有逻辑，下一次冷启动重新验签后生效。</summary>
        public void Rollback()
        {
            if (!CanRollback)
            {
                throw new InvalidOperationException("当前没有可回退的已确认版本，或已有待处理更新");
            }
            var next = _journal.Copy();
            next.pending = next.previous;
            Commit(next, "已安排回退 " + ShortKey(next.pending));
        }

        /// <summary>放弃尚未启用的候选，当前和历史版本不变。已验证的内容可供下次检查复用。</summary>
        public void CancelPending()
        {
            RequireIdle(true);
            if (!Pending)
            {
                return;
            }
            var next = _journal.Copy();
            next.pending = null;
            Commit(next, "已取消待启用版本");
        }

        /// <summary>显式选择基础版本。若当前就是内置版，只需撤销尚未启用的更新。</summary>
        public void RestoreBuiltin()
        {
            RequireIdle(true);
            if (IsBuiltin)
            {
                CancelPending();
                return;
            }
            var next = _journal.Copy();
            next.pending = RevPatchStore.BuiltinKey;
            Commit(next, "已安排恢复内置版本");
        }

        /// <summary>用户操作只允许在启动成功后执行，防止重入覆盖正在下载或正在验证的快照。</summary>
        private void RequireIdle(bool allowPending)
        {
            if (!_initialized || Busy || IsTrial || RevBundleGroups.Busy)
            {
                throw new InvalidOperationException("当前版本尚未就绪或有下载正在进行");
            }
            if (!allowPending && Pending)
            {
                throw new InvalidOperationException("已有下载完成的版本，请重启游戏或撤销后再检查");
            }
        }

        /// <summary>只有持久化成功才可替换内存记录，同时使以前持有的检查结果失效。</summary>
        private void Commit(RevPatchJournal next, string action)
        {
            try
            {
                _store.Commit(next, action);
                _journal = next;
                _checked = null;
            }
            catch (Exception exception)
            {
                LastError = "无法保存补丁版本记录。" + exception.Message;
                throw;
            }
        }

        /// <summary>诊断记录只显示哈希前缀，版本选择和校验始终使用完整摘要。</summary>
        private static string ShortKey(string key)
        {
            return key == RevPatchStore.BuiltinKey ? "内置" : key.Substring(0, 9);
        }

        /// <summary>同时记录逻辑与资源摘要，便于对照实际运行的一对版本。</summary>
        private static string Version(RevPatchRelease release)
        {
            return "逻辑 " + release.codeVersion.Substring(0, 8) + " 资源 " + release.resourceVersion.Substring(0, 8);
        }
    }
}
