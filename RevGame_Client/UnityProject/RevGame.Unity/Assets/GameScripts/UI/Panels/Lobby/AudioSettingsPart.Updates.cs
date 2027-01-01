using System;
using RevGame.Flow;
using Revolution;
using UnityEngine;
using UnityEngine.UI;
using Ink = RevGame.UI.SettingsInk.Style;

namespace RevGame.UI
{
    /// <summary>大厅设置的版本页。沿用设置卡片的字体、美术和安全区，完整包和精简包使用同一个更新会话。</summary>
    public abstract partial class AudioSettingsPart
    {
        /// <summary>仅在窗口打开期间订阅游戏流程，关闭时归还事件并取消本页发起的任务。</summary>
        private GameUpdates _updates;
        /// <summary>本页发起的操作编号，离场时不能取消后来由 GM 发起的另一轮任务。</summary>
        private int _ownedOperation = -1;
        /// <summary>同一次传输只在开始和结束时重排按钮，百分比变化不重新计算整页资源状态。</summary>
        private int _progressOperation = -1;
        /// <summary>版本与历史共用这个资源分页，完整包无需创建玩法列表。</summary>
        private RectTransform _updatePage;
        /// <summary>版本信息和缓存统计共用的三行正文，翻阅明细时隐藏。</summary>
        private RectTransform _updateBody;
        /// <summary>资源分页中的版本选择按钮。</summary>
        private SettingsInk _updateTab;
        /// <summary>精简包玩法与章节共用的页尾提示，版本页不显示。</summary>
        private Text _packHint;
        /// <summary>版本和维护复用这三个标题，顺序与下方三个取值一致。</summary>
        private readonly Text[] _versionTitles = new Text[3];
        /// <summary>安装包身份，维护时显示资源缓存的磁盘占用。</summary>
        private Text _clientVersion;
        /// <summary>当前和远端规则版本，维护时显示包含在缓存中的断点。</summary>
        private Text _logicVersion;
        /// <summary>当前和远端资源版本，维护时显示可回收的历史缓存。</summary>
        private Text _resourceVersion;
        /// <summary>展示状态摘要，不解释变更说明中的富文本标记。</summary>
        private Text _updateNote;
        /// <summary>稳定的两行预算，分开显示核心、已装玩法、逻辑和总量。</summary>
        private Text _updateSize;
        /// <summary>版本与资源维护互相切换，点击后才读取本地缓存统计。</summary>
        private SettingsInk _maintenanceAction;
        /// <summary>当前是否在资源维护页面，进入明细时保留原来的返回位置。</summary>
        private bool _maintaining;
        /// <summary>版本页检查或下载，维护页修复，读取期间返回，任务执行中可取消。</summary>
        private SettingsInk _updateAction;
        /// <summary>版本页查看记录，已有修复方案时重新核验，阅读页回到第一页。</summary>
        private SettingsInk _historyAction;
        /// <summary>版本页回退，维护页重新统计，阅读页翻到上一页。</summary>
        private SettingsInk _rollbackAction;
        /// <summary>版本页恢复内置，维护页清理历史，阅读页翻到下一页。</summary>
        private SettingsInk _restoreAction;
        /// <summary>查看本次更新或修复的完整包名和实际缺口。</summary>
        private SettingsInk _detailAction;
        /// <summary>重新获取远端计划，精简包维护时用来卸下可选文件。</summary>
        private SettingsInk _checkAgain;
        /// <summary>本页主动打开的二次确认。离场时撤销，防止关闭窗口后再提交旧操作。</summary>
        private GameConfirmation _updatePrompt;

        /// <summary>只装配本地控件。完整包直接进入版本页，精简包仍默认保留玩法资源。</summary>
        private void BuildUpdates(bool packs)
        {
            _updateTab = Pick(_downloadPage, "versionTab", "版本更新", packs ? 10 : -414, 223, 192, 54, ShowUpdates);
            _updatePage = Node(_downloadPage, "updatePanel", 0, 0, 1080, 790);
            _checkAgain = Pick(_updatePage, "recheck", "重新检查", 207, 223, 162, 54, RecheckVersion);
            _detailAction = Pick(_updatePage, "updateNotes", "更新明细", 409, 223, 190, 54, ReadUpdateDetails);
            _updateBody = Node(_updatePage, "versionBody", 0, 0, 1080, 790);
            _clientVersion = VersionRow(0, 150);
            _logicVersion = VersionRow(1, 65);
            _resourceVersion = VersionRow(2, -20);
            _maintenanceAction = Pick(_updateBody, "resourceTools", "资源维护", 397, 150, 192, 52, ToggleMaintenance);
            Draw(_updateBody, Ink.Paper, 0, -172, 1038, 198);
            _updateNote = Label(_updateBody, "", 0, -130, 954, 92, 23, DarkInk, TextAnchor.MiddleLeft);
            _updateNote.supportRichText = false;
            _updateNote.horizontalOverflow = HorizontalWrapMode.Wrap;
            _updateNote.verticalOverflow = VerticalWrapMode.Truncate;
            _updateSize = Label(_updateBody, "", 0, -222, 954, 74, 23, JadeInk, TextAnchor.MiddleRight);
            _updateSize.supportRichText = false;
            _historyAction = Pick(_updatePage, "versionHistory", "更新记录", -393, -342, 224, 64, OpenVersionHistory);
            _rollbackAction = Pick(_updatePage, "rollback", "回退版本", -145, -342, 224, 64, RollbackVersion);
            _restoreAction = Pick(_updatePage, "restoreBuiltin", "恢复内置", 103, -342, 224, 64, RestoreVersion);
            _updateAction = Pick(_updatePage, "checkVersion", "检查更新", 374, -342, 262, 64, UpdateVersion);
            _updateAction.Configure(Ink.Gold);
            SetUpdatesVisible(!packs);
        }

        /// <summary>首行给资源维护按钮留位，版本过长时只缩小文字，不能覆盖标题或按钮。</summary>
        private Text VersionRow(int index, float y)
        {
            Draw(_updateBody, Ink.Paper, 0, y, 1038, 74);
            _versionTitles[index] = Label(_updateBody, "", -335, y, 274, 54, 27, DarkInk, TextAnchor.MiddleLeft);
            var value = Label(_updateBody, "", index == 0 ? 47 : 144, y, index == 0 ? 454 : 654, 54, 25, JadeInk, TextAnchor.MiddleRight);
            value.supportRichText = false;
            value.resizeTextForBestFit = true;
            value.resizeTextMinSize = 19;
            value.resizeTextMaxSize = 25;
            return value;
        }

        /// <summary>绑定当前宿主。每次重开回到版本信息，不用旧窗口的页码和确认对象。</summary>
        private void BindUpdates()
        {
            _updates = RevServices.GetRequired<GameFlow>().Updates;
            _updates.Changed += RefreshVersionNotice;
            _ownedOperation = -1;
            _progressOperation = -1;
            _maintaining = false;
            CloseVersionReader();
        }

        /// <summary>离场先撤销提问和订阅，再按请求编号取消自己的工作。待启用的完整版本由流程保留。</summary>
        private void UnbindUpdates()
        {
            _updatePrompt?.Dispose();
            _updatePrompt = null;
            CloseVersionReader();
            if (_updates != null)
            {
                _updates.Changed -= RefreshVersionNotice;
                if (_ownedOperation == _updates.OperationId && _updates.Busy)
                {
                    _updates.Cancel();
                }
                _updates = null;
            }
            _ownedOperation = -1;
        }

        /// <summary>连续进度回调只修改当前可见的提示，防止重复遍历其他玩法文件或深拷贝目录。</summary>
        private void RefreshVersionNotice()
        {
            if (_updates == null || _downloadPage == null || !_downloadPage.gameObject.activeSelf)
            {
                return;
            }
            if (_updates.Busy && !_updates.Finishing && _progressOperation == _updates.OperationId)
            {
                if (_updatePage.gameObject.activeSelf)
                {
                    _updateNote.text = _updates.Maintaining ? _updates.MaintenanceNote : _updates.Message;
                }
                return;
            }
            _progressOperation = _updates.Busy ? _updates.OperationId : -1;
            RefreshDownloads();
        }

        /// <summary>版本页不遮盖玩法列表。切回列表时原按钮恢复，下载状态由原逻辑重新绘制。</summary>
        private void SetUpdatesVisible(bool show)
        {
            _updatePage.gameObject.SetActive(show);
            TintChoice(_updateTab, show);
            if (_modeList == null)
            {
                return;
            }
            _totalLabel.gameObject.SetActive(!show);
            _packHint.gameObject.SetActive(!show);
            _managePacks.gameObject.SetActive(!show);
            _allPacks.gameObject.SetActive(!show);
            if (show)
            {
                _modeList.gameObject.SetActive(false);
                _chapterList.gameObject.SetActive(false);
                TintChoice(_modes, false);
                TintChoice(_chapters, false);
            }
        }

        /// <summary>只在页面还持有流程时提交，记录本页实际发起的任务编号，拒绝的请求不能接管其他任务。</summary>
        private void SubmitVersionAction(Action<GameUpdates> action)
        {
            var owner = _updates;
            if (owner == null || !IsOpened)
            {
                return;
            }
            int previous = owner.OperationId;
            action(owner);
            if (owner.OperationId != previous)
            {
                _ownedOperation = owner.OperationId;
            }
        }

        /// <summary>精简包的资源管理与版本页共用维护入口。编辑器保留原有的分包预览操作。</summary>
        private void OpenPackManager()
        {
            if (Application.isEditor || _updates?.Enabled != true)
            {
                GameDownloads.Manage();
                return;
            }
            if (_downloadIndex < 0 && !_updates.Busy)
            {
                ShowUpdates();
                ToggleMaintenance();
            }
        }

        /// <summary>正在下载玩法资源时保留对应行上的取消入口，不能切到版本操作。</summary>
        private void ShowUpdates()
        {
            if (_downloadIndex >= 0 || _updates == null || _updates.Busy)
            {
                return;
            }
            bool changed = !_updatePage.gameObject.activeSelf || _maintaining || _readingPage >= 0;
            SetUpdatesVisible(true);
            _maintaining = false;
            CloseVersionReader();
            RefreshDownloads();
            if (changed)
            {
                RevealSettings(_updatePage, "sheet");
            }
        }

        /// <summary>打开维护页只统计本机文件，不自动修复或下载。回到版本页时保留尚未消费的合法更新计划。</summary>
        private void ToggleMaintenance()
        {
            if (_updates == null || _updates.Busy)
            {
                return;
            }
            bool before = _maintaining;
            if (_maintaining)
            {
                _maintaining = false;
            }
            else if (_updates.CanInspectCache)
            {
                _maintaining = true;
                SubmitVersionAction(updates => updates.InspectCache());
            }
            RefreshUpdatePage();
            if (_maintaining != before)
            {
                RevealSettings(_updateBody, "route");
            }
        }

        /// <summary>按钮文字和可点击性从同一状态绘制，不根据最后一次点击猜测操作结果。</summary>
        private static void VersionButton(SettingsInk button, string title, bool enabled)
        {
            button.GetComponentInChildren<Text>(true).text = title;
            button.GetComponent<Button>().interactable = enabled;
        }

        /// <summary>每次切页、进度变动和确认操作结束后才刷新，不在 Update 内轮询磁盘或网络。</summary>
        private void RefreshUpdatePage()
        {
            if (_updates == null)
            {
                return;
            }
            if (_modes != null)
            {
                _modes.GetComponent<Button>().interactable = !_updates.Busy;
                _chapters.GetComponent<Button>().interactable = !_updates.Busy;
            }
            if (_readingRequest != _updates.OperationId)
            {
                CloseVersionReader();
            }
            if (_updates.Busy)
            {
                _maintaining = _updates.Maintaining;
            }
            bool reading = _readingPage >= 0;
            _updateBody.gameObject.SetActive(!reading);
            _checkAgain.gameObject.SetActive(!reading && !_updates.Busy &&
                (_maintaining ? RevBundleGroups.Enabled : _updates.CanDownload));
            _detailAction.gameObject.SetActive(!reading && !_updates.Busy);
            if (reading)
            {
                RefreshVersionReader();
            }
            else if (_maintaining)
            {
                RefreshMaintenance();
            }
            else
            {
                RefreshVersionOverview();
            }
        }

        /// <summary>显示签名计划的实际大小。只要有内容变更，零字节候选也必须给出明确的启用按钮。</summary>
        private void RefreshVersionOverview()
        {
            _versionTitles[0].text = "客户端";
            _versionTitles[1].text = "游戏逻辑";
            _versionTitles[2].text = "游戏资源";
            _clientVersion.text = _updates.Host;
            _logicVersion.text = _updates.Logic;
            _resourceVersion.text = _updates.Resources;
            _updateNote.text = _updates.Message;
            _updateSize.text = _updates.Sizes;
            VersionButton(_maintenanceAction, "资源维护", _updates.CanInspectCache);
            VersionButton(_historyAction, "更新记录", !_updates.Busy);
            VersionButton(_detailAction, _updates.HasChanges ? "更新明细" : "查看说明", true);
            VersionButton(_checkAgain, "重新检查", _updates.CanDownload);
            VersionButton(_rollbackAction, "回退版本", _updates.CanRollback);
            VersionButton(_restoreAction, "恢复内置", _updates.CanRestore);
            string title = _updates.Busy ? "取消" : _updates.LiveTrial ? "确认预览" : _updates.Pending ? "取消待更新" :
                _updates.CanDownload ? "立即更新" : "检查更新";
            VersionButton(_updateAction, title, _updates.Enabled);
        }

        /// <summary>断点已经计入缓存总计，不把它加到可清理大小里。维护阶段仍使用原主按钮停止操作。</summary>
        private void RefreshMaintenance()
        {
            _versionTitles[0].text = "资源缓存";
            _versionTitles[1].text = "其中断点";
            _versionTitles[2].text = "可清理历史";
            _clientVersion.text = _updates.CacheSize;
            _logicVersion.text = _updates.PartialSize;
            _resourceVersion.text = _updates.ReclaimableSize;
            _updateNote.text = _updates.MaintenanceNote;
            _updateSize.text = _updates.RepairSizes;
            VersionButton(_maintenanceAction, "返回版本", !_updates.Busy);
            VersionButton(_historyAction, _updates.CanRepair ? "重新核验" : "更新记录", !_updates.Busy);
            VersionButton(_detailAction, _updates.HasRepairPlan ? "修复明细" : "查看说明", true);
            VersionButton(_checkAgain, "清理可选", _updates.CanClear);
            VersionButton(_rollbackAction, "重新统计", _updates.CanInspectCache);
            VersionButton(_restoreAction, "清理历史", _updates.CanTrim);
            string title = _updates.Finishing ? "收尾中" : _updates.Busy ? "取消" : _updates.CanRepair ? "确认修复" : "检查修复";
            VersionButton(_updateAction, title, !_updates.Finishing && (_updates.Busy || _updates.CanMaintain));
        }

        /// <summary>窗口和操作序号必须都相同，才能按玩家刚刚看到的版本与下载量提交。</summary>
        private void ConfirmVersion(string title, string body, Action<GameUpdates> submit)
        {
            var current = _updates;
            if (current == null || _updatePrompt?.IsOpen == true)
            {
                return;
            }
            int request = current.OperationId;
            _updatePrompt = new GameConfirmation(title, body, "确定", "取消", () =>
            {
                if (this == null || !IsOpened || !ReferenceEquals(current, _updates))
                {
                    return;
                }
                if (current.OperationId != request)
                {
                    new GameConfirmation("版本已变化", "刚才的操作没有执行，请重新核对当前版本。", null, "关闭");
                    return;
                }
                SubmitVersionAction(submit);
            });
        }

        /// <summary>版本页重新检查会替换原先的方案。维护页只在精简包上允许主动卸下可选内容。</summary>
        private void RecheckVersion()
        {
            if (_maintaining)
            {
                ConfirmVersion("清理可选资源", "保留核心、回退版本和续传数据。\n下次进入相关玩法可能需要重新下载。", updates => updates.ClearOptional());
                return;
            }
            SubmitVersionAction(updates => updates.Check());
        }

        /// <summary>阅读时回到第一页，已有修复计划时允许重新核验，其余时候查看历史。</summary>
        private void OpenVersionHistory()
        {
            if (_readingPage >= 0)
            {
                _readingPage = 0;
                RefreshUpdatePage();
            }
            else if (_maintaining && _updates.CanRepair)
            {
                SubmitVersionAction(updates => updates.CheckRepair());
            }
            else
            {
                OpenVersionReader("更新记录", _updates.History);
            }
        }

        /// <summary>阅读时翻页，维护时重新统计资源，普通版本页明确回退范围并保留所有存档。</summary>
        private void RollbackVersion()
        {
            if (_readingPage >= 0)
            {
                _readingPage = Math.Max(0, _readingPage - 1);
                RefreshUpdatePage();
            }
            else if (_maintaining)
            {
                SubmitVersionAction(updates => updates.InspectCache());
            }
            else
            {
                ConfirmVersion("回退版本", "下次启动使用上一个可用版本，保留玩家存档。", updates => updates.Rollback());
            }
        }

        /// <summary>清理历史只释放无人引用的旧包。恢复内置只切换版本，不删除独立缓存。</summary>
        private void RestoreVersion()
        {
            if (_readingPage >= 0)
            {
                ++_readingPage;
                RefreshUpdatePage();
            }
            else if (_maintaining)
            {
                ConfirmVersion("清理历史缓存", $"预计可清理 {_updates.ReclaimableSize}。\n保留当前版、上个版本和续传数据。", updates => updates.ClearHistoryCache());
            }
            else
            {
                ConfirmVersion("恢复内置", "下次启动使用安装包内的版本，保留玩家存档。", updates => updates.RestoreBuiltin());
            }
        }

        /// <summary>检查修复仅读本机，玩家再次确认才补缺口。普通检查与更新同样需要两次独立提交。</summary>
        private void UpdateVersion()
        {
            if (_readingPage >= 0)
            {
                CloseVersionReader();
                RefreshUpdatePage();
                RevealSettings(_updateBody, "route");
            }
            else if (_updates.Busy)
            {
                _updates.Cancel();
            }
            else if (_maintaining)
            {
                if (_updates.CanRepair)
                {
                    ConfirmVersion("修复当前资源", _updates.RepairSizes + "\n只下载当前版本缺少的资源。", updates => updates.RepairInstalled());
                }
                else
                {
                    SubmitVersionAction(updates => updates.CheckRepair());
                }
            }
            else if (_updates.LiveTrial)
            {
                ConfirmVersion("确认预览", "保留当前试用的逻辑，重新启动后仍将使用。", updates => updates.ConfirmPreview());
            }
            else if (_updates.Pending)
            {
                ConfirmVersion("取消待更新", "保持当前版本，不影响已验证的缓存文件。", updates => updates.CancelPending());
            }
            else if (_updates.CanDownload)
            {
                ConfirmVersion("更新游戏", _updates.Sizes + "\n下载完成后需重启游戏。", updates => updates.Download());
            }
            else
            {
                SubmitVersionAction(updates => updates.Check());
            }
        }
    }
}
