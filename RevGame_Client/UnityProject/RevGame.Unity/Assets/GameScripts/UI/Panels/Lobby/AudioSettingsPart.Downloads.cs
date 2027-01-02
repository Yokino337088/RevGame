using System;
using Revolution;
using UnityEngine;
using UnityEngine.UI;
using Ink = RevGame.UI.SettingsInk.Style;

namespace RevGame.UI
{
    /// <summary>大厅精简版使用的可选玩法页，沿用设置卡设计坐标和安全区。</summary>
    public abstract partial class AudioSettingsPart
    {
        /// <summary>前五行是独立玩法和书册，后五行按远征章节排序。</summary>
        private const int ModeCount = 5;
        /// <summary>同一张下载清单驱动两个分页，组名与发布端保持一致。</summary>
        private static readonly (string Key, string Title, string Note, Ink Icon)[] Packs =
        {
            ("Endless", "无尽模式", "无尽战场与专属音乐", Ink.DownloadEndless),
            ("Pvp", "围棋与决斗", "九路围棋、联机与决斗演出", Ink.Stones),
            ("Memories", "鸦鸦回忆", "章节回忆与收藏插画", Ink.DownloadMemories),
            ("Cottage", "小屋剧情", "小屋场景、立绘与剧情", Ink.DownloadCottage),
            ("ProjectBook", "项目开源", "工程介绍与赞助页", Ink.DownloadMemories),
            ("Chapter02", "第二章", "村庄", Ink.Mountain),
            ("Chapter03", "第三章", "湖畔", Ink.Mountain),
            ("Chapter04", "第四章", "沼泽", Ink.Mountain),
            ("Chapter05", "第五章", "冰原", Ink.Mountain),
            ("Chapter06", "第六章", "神殿", Ink.Mountain)
        };

        /// <summary>行内引用只在创建时解析。</summary>
        private sealed class DownloadRow
        {
            /// <summary>常态说明。</summary>
            public Text Note;
            /// <summary>章节下载时标题向上让出进度条。</summary>
            public Text Title;
            /// <summary>总大小与下载进度。</summary>
            public Text Size;
            /// <summary>操作按钮。</summary>
            public SettingsInk Action;
            /// <summary>下载箭头。</summary>
            public SettingsInk Arrow;
            /// <summary>状态文字。</summary>
            public Text Caption;
            /// <summary>进度背景。</summary>
            public SettingsInk Track;
            /// <summary>进度填充。</summary>
            public SettingsInk Fill;
            /// <summary>完成勾选。</summary>
            public SettingsInk Done;
        }

        /// <summary>第三页及页签。</summary>
        private RectTransform _downloadPage;
        /// <summary>当前页高亮。</summary>
        private SettingsInk _downloadTab;
        /// <summary>两个列表互斥，切换时复用同一次下载。</summary>
        private RectTransform _modeList, _chapterList;
        /// <summary>页内分组选择按钮。</summary>
        private SettingsInk _modes, _chapters;

        /// <summary>按玩法和章节切换列表，退出版本页后恢复本机分包统计。</summary>
        private void SelectDownloads(bool chapters)
        {
            if (_updates?.Busy == true)
            {
                return;
            }
            RectTransform active = chapters ? _chapterList : _modeList;
            bool changed = !active.gameObject.activeSelf;
            if (_updatePage != null)
            {
                SetUpdatesVisible(false);
            }
            _modeList.gameObject.SetActive(!chapters);
            _chapterList.gameObject.SetActive(chapters);
            TintChoice(_modes, !chapters);
            TintChoice(_chapters, chapters);
            if (_updates != null)
            {
                RefreshDownloads();
            }
            if (changed)
            {
                RevealSettings(active, "list");
            }
        }
        /// <summary>模式对应的行控件。</summary>
        private DownloadRow[] _packRows;
        /// <summary>磁盘汇总。</summary>
        private Text _totalLabel;
        /// <summary>批量操作。</summary>
        private SettingsInk _allPacks, _managePacks;
        /// <summary>空闲为 -1，全部为行数。</summary>
        private int _downloadIndex = -1;
        /// <summary>关闭和手动取消共用停止信号。</summary>
        private bool _cancelDownload;

        /// <summary>首次打开声音页只装配入口和原挂点，保留子页在卡片中的顺序。</summary>
        private void BuildDownloads()
        {
            _downloadTab = Pick(_card, "tabDownloads", "资源与更新", 201, 326, 174, 68, () => SelectPage(false, true));
            _downloadTab.GetComponentInChildren<Text>(true).fontSize = 25;
            _downloadPage = Node(_card, "downloads", 0, 0, 1100, 800);
            _downloadPage.gameObject.SetActive(false);
        }

        /// <summary>当前装配任务的代次。关闭或重开后旧任务不能改动选中页。</summary>
        private int _downloadBuildVersion;
        /// <summary>玩家提前点击时等最后一行准备好再一次显示，中途切到别的页就放弃显示。</summary>
        private bool _showAfterBuild;
        /// <summary>关闭时可以暂停静态控件创建，复用设置实例时从下一行继续。</summary>
        private System.Collections.Generic.IEnumerator<int> _downloadBuilder;

        /// <summary>设置真实展开后才准备本地节点，不启动目录访问、版本检查或下载会话。</summary>
        private async RevTask PrepareDownloadPageAsync(int version)
        {
            float afterEntry = Time.unscaledTime + .4f;
            while (this != null && IsOpened && !_closing && version == _downloadBuildVersion && _updatePage == null)
            {
                await RevTask.Yield();
                if (this == null || !IsOpened || _closing || version != _downloadBuildVersion)
                {
                    return;
                }
                if (!_showAfterBuild && Time.unscaledTime < afterEntry)
                {
                    continue;
                }
                _downloadBuilder ??= BuildDownloadContent().GetEnumerator();
                if (!_downloadBuilder.MoveNext())
                {
                    _downloadBuilder.Dispose();
                    _downloadBuilder = null;
                    if (_showAfterBuild)
                    {
                        SelectPage(false, true);
                    }
                    return;
                }
            }
        }

        /// <summary>资源页始终在隐藏状态装配，每帧至多两行。回调与实际读取都留给真实的页签选择。</summary>
        private System.Collections.Generic.IEnumerable<int> BuildDownloadContent()
        {
            if (!Application.isEditor && !RevBundleGroups.Enabled)
            {
                BuildUpdates(false);
                yield break;
            }
            _modeList = Node(_downloadPage, "modes", 0, 0, 1050, 580);
            _chapterList = Node(_downloadPage, "chapters", 0, 0, 1050, 580);
            _modes = Pick(_downloadPage, "modePacks", "玩法资源", -414, 223, 200, 54, () => SelectDownloads(false));
            _chapters = Pick(_downloadPage, "chapterPacks", "远征章节", -199, 223, 200, 54, () => SelectDownloads(true));
            _totalLabel = Label(_downloadPage, "", 316, 224, 392, 46, 22, JadeInk, TextAnchor.MiddleRight);
            _packRows = new DownloadRow[Packs.Length];
            for (int i = 0; i < Packs.Length; i++)
            {
                int index = i;
                var pack = Packs[i];
                bool chapter = i >= ModeCount;
                const float height = 88;
                float y = 145 - (chapter ? i - ModeCount : i) * 96;
                var row = Node(chapter ? _chapterList : _modeList, pack.Key, 0, y, 1038, height);
                Draw(row, Ink.Paper, 0, 0, 1038, height);
                Draw(row, pack.Icon, -446, 0, 54, 54);
                var title = Label(row, chapter ? pack.Title + " · " + pack.Note : pack.Title, -198, chapter ? 0 : 18, 350, 52, 29, DarkInk, TextAnchor.MiddleLeft);
                var item = new DownloadRow { Title = title };
                _packRows[i] = item;
                item.Note = Label(row, pack.Note, -141, -19, 464, 35, 22, JadeInk, TextAnchor.MiddleLeft);
                item.Size = Label(row, "", 126, 0, 218, 48, 26, DarkInk, TextAnchor.MiddleRight);
                item.Track = Draw(row, Ink.Track, -176, -22, 382, 34);
                item.Fill = Draw(row, Ink.Track, -176, -22, 382, 34);
                item.Fill.Configure(Ink.Track, true);
                item.Action = Pick(row, "download", "下载", 383, 0, 200, 66, () => StartPack(index));
                item.Caption = item.Action.GetComponentInChildren<Text>(true);
                item.Arrow = Draw(item.Action.transform, Ink.DownloadArrow, -47, 0, 16, 16);
                item.Done = Draw(row, Ink.DownloadDone, 330, 0, 14, 14);
                if (i % 2 == 1)
                {
                    yield return i;
                }
            }
            SelectDownloads(false);
            _packHint = Label(_downloadPage, "第一章已内置，备战时预取下一章", -284, -342, 454, 46, 24, DarkInk, TextAnchor.MiddleLeft);
            _managePacks = Pick(_downloadPage, "managePacks", "资源管理", 130, -342, 210, 64, OpenPackManager);
            _allPacks = Pick(_downloadPage, "allPacks", "全部下载", 386, -342, 244, 64, () => StartPack(Packs.Length));
            _allPacks.Configure(Ink.Gold);
            _allPacks.GetComponentInChildren<Text>(true).rectTransform.anchoredPosition = new Vector2(21, 0);
            Draw(_allPacks.transform, Ink.DownloadArrow, -65, 0, 12, 12).color = DarkInk;
            yield return Packs.Length;
            BuildUpdates(true);
        }

        /// <summary>切页和操作完成时更新资源行。清单等待期间保持与可下载状态相同的箭头和文字间距。</summary>
        private void RefreshDownloads()
        {
            if (_downloadPage == null || !_downloadPage.gameObject.activeSelf)
            {
                return;
            }
            _updateTab.GetComponent<Button>().interactable = _downloadIndex < 0;
            if (_updatePage.gameObject.activeSelf)
            {
                RefreshUpdatePage();
                return;
            }
#if UNITY_EDITOR
            bool waiting = !RevBundleGroups.Enabled || GameDownloads.Connecting;
            if (waiting)
            {
                _totalLabel.text = GameDownloads.Connecting ? "正在读取 GitHub 清单…" : "清单未就绪，请重试";
                foreach (var entry in _packRows)
                {
                    entry.Size.text = "—";
                    entry.Action.enabled = true;
                    entry.Caption.text = "下载";
                    entry.Caption.rectTransform.anchoredPosition = new Vector2(24, 0);
                    entry.Arrow.gameObject.SetActive(true);
                    entry.Action.GetComponent<Button>().interactable = false;
                    entry.Track.gameObject.SetActive(false);
                    entry.Fill.gameObject.SetActive(false);
                    entry.Done.gameObject.SetActive(false);
                }
                _managePacks.GetComponent<Button>().interactable = false;
                _allPacks.GetComponentInChildren<Text>().text = "重新连接";
                _allPacks.GetComponent<Button>().interactable = !GameDownloads.Connecting;
                return;
            }
#endif
            long total = RevBundleGroups.TotalBytes(null);
            long left = RevBundleGroups.MissingBytes(null);
            _totalLabel.text = $"已下载  {(total-left)/1000000f:F2} / {total/1000000f:F2} MB";
            for (int i = 0; i < Packs.Length; i++)
            {
                var row = _packRows[i];
                bool active = i == _downloadIndex;
                bool done = !active && RevBundleGroups.MissingBytes(Packs[i].Key) == 0;
                row.Note.gameObject.SetActive(!active && i < ModeCount);
                if (i >= ModeCount)
                {
                    row.Title.rectTransform.anchoredPosition = new Vector2(-198, active ? 14 : 0);
                }
                row.Track.gameObject.SetActive(active);
                row.Fill.gameObject.SetActive(active);
                long size = done ? RevBundleGroups.TotalBytes(Packs[i].Key) : RevBundleGroups.MissingBytes(Packs[i].Key);
                row.Size.text = $"{size/1000000f:F2} MB";
                row.Action.GetComponent<Button>().interactable = !done && (_downloadIndex < 0 || active);
                row.Action.enabled = !done;
                row.Arrow.gameObject.SetActive(!done && !active);
                bool completed = done && !row.Done.gameObject.activeSelf;
                row.Done.gameObject.SetActive(done);
                // 只有成功得到本机回执的那一行亮起，不在传输的每次进度通知中重播。
                if (completed && size > 0)
                {
                    RevealSettings(row.Done.transform, "float");
                }
                row.Caption.text = done ? (size == 0 ? "已内置" : "已下载") : active ? "取消" : "下载";
                row.Caption.rectTransform.anchoredPosition = new Vector2(active ? 0 : 24, 0);
                row.Caption.color = done ? JadeInk : DarkInk;
            }
            _modes.GetComponent<Button>().interactable = _downloadIndex < 0;
            _chapters.GetComponent<Button>().interactable = _downloadIndex < 0;
#if UNITY_EDITOR
            if (RevBundleGroups.PreviewPlatform != null)
            {
                _totalLabel.text = RevBundleGroups.PreviewPlatform + "  " + _totalLabel.text;
                if (GameDownloads.CommandBusy)
                {
                    _totalLabel.text = "GM 下载中";
                    foreach (var item in _packRows)
                    {
                        item.Action.GetComponent<Button>().interactable = false;
                    }
                    _allPacks.GetComponent<Button>().interactable = false;
                    _managePacks.GetComponent<Button>().interactable = false;
                    return;
                }
                for (int i = 0; i < Packs.Length; i++)
                {
                    if (RevBundleGroups.TotalBytes(Packs[i].Key) == 0)
                    {
                        _packRows[i].Caption.text = "未发布";
                        _packRows[i].Done.gameObject.SetActive(false);
                    }
                }
            }
#endif
            bool all = _downloadIndex == Packs.Length;
            _managePacks.GetComponent<Button>().interactable = _downloadIndex < 0;
            _allPacks.GetComponent<Button>().interactable = all || (_downloadIndex < 0 && left > 0);
            _allPacks.GetComponentInChildren<Text>().text = all ? "取消下载" : left == 0 ? "已全部下载" : "全部下载";
        }

        /// <summary>重复点击当前下载按钮表示取消，其余入口等待本次完成。</summary>
        private void StartPack(int index)
        {
            if (_updates?.Busy == true)
            {
                return;
            }
#if UNITY_EDITOR
            if (!RevBundleGroups.Enabled)
            {
                GameDownloads.StartEditor(GameDownloads.DefaultPlatform);
                return;
            }
#endif
            if (_downloadIndex >= 0)
            {
                _cancelDownload = true;
                return;
            }
            DownloadPackAsync(index).Forget();
        }

        /// <summary>内容校验及临时文件归框架管理，面板只更新可见的进度和回执。</summary>
        private async RevTask DownloadPackAsync(int index)
        {
            _cancelDownload = false;
            _downloadIndex = index;
            bool all = index == Packs.Length;
            int last = -1;
            RefreshDownloads();
            if (!all)
            {
                Place(_packRows[index].Fill.rectTransform, -359, -22, 16, 34);
            }
            try
            {
                await RevBundleGroups.EnsureGroupAsync(all ? null : Packs[index].Key, (done, total) =>
                {
                    int percent = (int)(100 * done / Math.Max(1, total));
                    if (this == null || _cancelDownload || percent == last)
                    {
                        return;
                    }
                    last = percent;
                    _totalLabel.text = $"正在下载  {done/1000000f:F2} / {total/1000000f:F2} MB";
                    if (!all)
                    {
                        var row = _packRows[index];
                        row.Size.text = percent + "%";
                        float width = Mathf.Max(16, 382f * percent / 100);
                        Place(row.Fill.rectTransform, -367 + width / 2, -22, width, 34);
                    }
                }, () => this == null || _cancelDownload);
            }
            catch (OperationCanceledException)
            {
                // 已验证的分包可以在下次下载中复用。
            }
            catch (Exception error)
            {
                RevLog.Warn(error.Message, "RevGame");
                if (this != null && IsOpened && !_cancelDownload && !GameDownloads.ShowBudgetNotice(error))
                {
                    new GameConfirmation("下载失败", "请检查网络、磁盘空间和写入权限。", "重试", "关闭", () => StartPack(index));
                }
            }
            finally
            {
                _downloadIndex = -1;
                if (this != null && IsOpened)
                {
                    RefreshDownloads();
                }
            }
        }
    }
}
