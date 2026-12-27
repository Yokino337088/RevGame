using System;
using RevGame.Flow;
using Revolution;
using UnityEngine;
using UnityEngine.UI;
using Ink = RevGame.UI.SettingsInk.Style;

namespace RevGame.UI
{
    /// <summary>大厅设置的第三个资源分页，沿用设置卡片原有的字体、按钮、描边和布局坐标。</summary>
    public abstract partial class AudioSettingsPart
    {
        /// <summary>仅在打开期间订阅流程拥有的更新会话，关闭不销毁已验证的方案。</summary>
        private GameUpdates _updates;
        /// <summary>版本与历史共用这一页，完整包无需显示玩法下载列表。</summary>
        private RectTransform _updatePage;
        /// <summary>资源分页选择器，新版完整包只有一个版本入口。</summary>
        private SettingsInk _updateTab;
        /// <summary>精简包玩法与章节共用的页尾提示，版本页不显示。</summary>
        private Text _packHint;
        /// <summary>安装包版本与宿主摘要。</summary>
        private Text _clientVersion;
        /// <summary>当前和远端规则版本，只有发生变化才显示箭头。</summary>
        private Text _logicVersion;
        /// <summary>当前和远端资源版本。</summary>
        private Text _resourceVersion;
        /// <summary>显示签名更新说明、失败原因或版本历史。</summary>
        private Text _updateNote;
        /// <summary>显示两类文件的缺失量或记录页码。</summary>
        private Text _updateSize;
        /// <summary>检查、下载、取消由同一主按钮按实际状态切换。</summary>
        private SettingsInk _updateAction;
        /// <summary>进入与退出更新记录。</summary>
        private SettingsInk _historyAction;
        /// <summary>普通模式回退，记录模式显示上一页。</summary>
        private SettingsInk _rollbackAction;
        /// <summary>普通模式恢复内置，记录模式显示下一页。</summary>
        private SettingsInk _restoreAction;
        /// <summary>历史记录每次展示三行，负数表示在查看当前更新。</summary>
        private int _historyIndex = -1;
        /// <summary>整份更新说明和历史记录都按三行一页显示，避免长说明在小屏上被截断。</summary>
        private string[] _readingLines = Array.Empty<string>();
        /// <summary>当前翻阅的是说明还是历史。</summary>
        private bool _readingNotes;
        /// <summary>操作序号变化时丢弃旧说明，避免读着旧版本却确认新版本。</summary>
        private int _readingRequest;
        /// <summary>查看完整更新说明的入口，不与玩法列表总量同时出现。</summary>
        private SettingsInk _detailAction;
        /// <summary>可重新获取版本，避免长时间停留后只能下载陈旧的方案。</summary>
        private SettingsInk _checkAgain;
        /// <summary>本页主动打开的二次确认。离场时撤销，防止问题框在下一页提交旧操作。</summary>
        private GameConfirmation _updatePrompt;

        /// <summary>创建卡片时只布置静态控件。完整包直接进入版本页，精简包仍默认保留玩法资源。</summary>
        private void BuildUpdates(bool packs)
        {
            _updateTab = Pick(_downloadPage, "versionTab", "版本更新", packs ? 10 : -414, 223, 192, 54, ShowUpdates);
            _updatePage = Node(_downloadPage, "updatePanel", 0, 0, 1080, 790);
            _checkAgain = Pick(_updatePage, "recheck", "重新检查", 207, 223, 162, 54, () => _updates.Check());
            _detailAction = Pick(_updatePage, "updateNotes", "查看说明", 409, 223, 190, 54, () => ReadVersionText(true));
            _clientVersion = VersionRow("客户端", 150);
            _logicVersion = VersionRow("游戏逻辑", 65);
            _resourceVersion = VersionRow("游戏资源", -20);
            Draw(_updatePage, Ink.Paper, 0, -172, 1038, 198);
            _updateNote = Label(_updatePage, "", 0, -145, 954, 120, 24, DarkInk, TextAnchor.MiddleLeft);
            _updateNote.supportRichText = false;
            _updateNote.horizontalOverflow = HorizontalWrapMode.Wrap;
            _updateNote.verticalOverflow = VerticalWrapMode.Truncate;
            _updateSize = Label(_updatePage, "", 0, -232, 964, 46, 23, JadeInk, TextAnchor.MiddleRight);
            _historyAction = Pick(_updatePage, "versionHistory", "更新记录", -393, -342, 224, 64, ToggleHistory);
            _rollbackAction = Pick(_updatePage, "rollback", "回退版本", -145, -342, 224, 64, RollbackVersion);
            _restoreAction = Pick(_updatePage, "restoreBuiltin", "恢复内置", 103, -342, 224, 64, RestoreVersion);
            _updateAction = Pick(_updatePage, "checkVersion", "检查更新", 374, -342, 262, 64, UpdateVersion);
            _updateAction.Configure(Ink.Gold);
            SetUpdatesVisible(!packs);
        }

        /// <summary>版本行左侧名称保持对齐，右侧展示实际摘要，未查询时不伪造远端版本。</summary>
        private Text VersionRow(string title, float y)
        {
            Draw(_updatePage, Ink.Paper, 0, y, 1038, 74);
            Label(_updatePage, title, -287, y, 370, 54, 28, DarkInk, TextAnchor.MiddleLeft);
            return Label(_updatePage, "", 166, y, 610, 54, 25, JadeInk, TextAnchor.MiddleRight);
        }

        /// <summary>打开设置后按当前宿主重新订阅，避免同一面板池化后持有过期流程。</summary>
        private void BindUpdates()
        {
            _updates = RevServices.GetRequired<GameFlow>().Updates;
            _updates.Changed += RefreshDownloads;
            _historyIndex = -1;
        }

        /// <summary>关闭设置先解绑通知再停止网络。已完成的待启用版本不会因面板关闭而删除。</summary>
        private void UnbindUpdates()
        {
            _updatePrompt?.Dispose();
            _updatePrompt = null;
            if (_updates != null)
            {
                _updates.Changed -= RefreshDownloads;
                if (_updates.Busy)
                {
                    _updates.Cancel();
                }
                _updates = null;
            }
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

        /// <summary>玩法包尚在写入时不能抢占文件。用户仍可在对应行取消下载。</summary>
        private void ShowUpdates()
        {
            if (_downloadIndex >= 0)
            {
                return;
            }
            SetUpdatesVisible(true);
            _historyIndex = -1;
            RefreshDownloads();
        }

        /// <summary>按钮文字和可点击性始终从同一个本地状态绘制。</summary>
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
            _clientVersion.text = _updates.Host;
            _logicVersion.text = _updates.Logic;
            _resourceVersion.text = _updates.Resources;
            if (_modes != null)
            {
                _modes.GetComponent<Button>().interactable = !_updates.Busy;
                _chapters.GetComponent<Button>().interactable = !_updates.Busy;
            }
            if (_readingRequest != _updates.OperationId)
            {
                _historyIndex = -1;
            }
            bool history = _historyIndex >= 0;
            _checkAgain.gameObject.SetActive(!history && _updates.CanDownload);
            _detailAction.gameObject.SetActive(!history && !_updates.Busy && _updates.Message.Length > 0);
            VersionButton(_historyAction, history ? "返回版本" : "更新记录", !_updates.Busy);
            if (history)
            {
                var lines = _readingLines;
                int pages = Math.Max(1, (lines.Length + 2) / 3);
                _historyIndex = Mathf.Clamp(_historyIndex, 0, pages - 1);
                int start = _historyIndex * 3;
                _updateNote.text = string.Join("\n", lines, start, Math.Min(3, lines.Length - start));
                _updateSize.text = (_readingNotes ? "更新说明" : "更新记录") + $"    {_historyIndex + 1} / {pages}";
                VersionButton(_rollbackAction, "上一页", _historyIndex > 0);
                VersionButton(_restoreAction, "下一页", _historyIndex + 1 < pages);
                VersionButton(_updateAction, "返回", true);
                return;
            }
            _updateNote.text = _updates.Message;
            _updateSize.text = _updates.Sizes;
            VersionButton(_rollbackAction, "回退版本", _updates.CanRollback);
            VersionButton(_restoreAction, "恢复内置", _updates.CanRestore);
            string title = _updates.Busy ? "取消" : _updates.LiveTrial ? "确认预览" : _updates.Pending ? "取消待更新" :
                _updates.CanDownload ? "立即更新" : "检查更新";
            VersionButton(_updateAction, title, _updates.Enabled);
        }

        /// <summary>在同一张卡片展示本地更新历史，没有网络费用。</summary>
        private void ToggleHistory()
        {
            if (_historyIndex < 0)
            {
                ReadVersionText(false);
                return;
            }
            _historyIndex = -1;
            _readingLines = Array.Empty<string>();
            RefreshUpdatePage();
        }

        /// <summary>先按换行、再按完整文字元素切段，中文和组合字符不会在翻页时从中间断开。</summary>
        private void ReadVersionText(bool notes)
        {
            if (_updates == null || _updates.Busy)
            {
                return;
            }
            _readingNotes = notes;
            _readingRequest = _updates.OperationId;
            string text = notes ? _updates.Message : _updates.History;
            var rows = new System.Collections.Generic.List<string>();
            foreach (var line in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int[] starts = System.Globalization.StringInfo.ParseCombiningCharacters(line);
                for (int index = 0; index < starts.Length; index += 32)
                {
                    int end = index + 32 < starts.Length ? starts[index + 32] : line.Length;
                    rows.Add(line.Substring(starts[index], end - starts[index]));
                }
            }
            _readingLines = rows.ToArray();
            _historyIndex = 0;
            RefreshUpdatePage();
        }

        /// <summary>危险操作绑定到提问时的会话，迟到的选择不能带到下次开窗。</summary>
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
                if (this != null && IsOpened && ReferenceEquals(current, _updates))
                {
                    if (current.OperationId != request)
                    {
                        new GameConfirmation("版本已变化", "刚才的操作没有执行，请重新核对当前版本。", null, "关闭");
                        return;
                    }
                    submit(current);
                }
            });
        }

        /// <summary>记录页翻页，普通页提示回退范围，存档不随版本回滚。</summary>
        private void RollbackVersion()
        {
            if (_historyIndex >= 0)
            {
                _historyIndex = Math.Max(0, _historyIndex - 1);
                RefreshUpdatePage();
                return;
            }
            ConfirmVersion("回退版本", "下次启动使用上一个可用版本，保留玩家存档。", updates => updates.Rollback());
        }

        /// <summary>恢复安装包内的原始逻辑与资源，不清除已下载的独立缓存。</summary>
        private void RestoreVersion()
        {
            if (_historyIndex >= 0)
            {
                ++_historyIndex;
                RefreshUpdatePage();
                return;
            }
            ConfirmVersion("恢复内置", "下次启动使用安装包内的版本，保留玩家存档。", updates => updates.RestoreBuiltin());
        }

        /// <summary>先检查，再展示本机缺口，玩家明确选择后才下载。收尾期间只发取消信号。</summary>
        private void UpdateVersion()
        {
            if (_historyIndex >= 0)
            {
                ToggleHistory();
            }
            else if (_updates.Busy)
            {
                _updates.Cancel();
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
                _updates.Check();
            }
        }
    }
}
