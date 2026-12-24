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
        /// <summary>顺序与画稿一致，独立小屋追加在回忆下方。</summary>
        private static readonly (string Key, string Title, string Note, Ink Icon)[] Packs =
        {
            ("Endless", "无尽模式", "无尽战场与专属音乐", Ink.DownloadEndless),
            ("Pvp", "围棋与决斗", "九路围棋、联机与决斗演出", Ink.Stones),
            ("Memories", "鸦鸦回忆", "章节回忆与收藏插画", Ink.DownloadMemories),
            ("Cottage", "小屋剧情", "小屋场景、立绘与剧情", Ink.DownloadCottage)
        };

        /// <summary>行内引用只在创建时解析。</summary>
        private sealed class DownloadRow
        {
            /// <summary>常态说明。</summary>
            public Text Note;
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

        /// <summary>复用原设置卡、轨道与按钮，仅替换图标。</summary>
        private void BuildDownloads()
        {
            _downloadTab = Pick(_card, "tabDownloads", "资源下载", 201, 326, 174, 68, () => SelectPage(false, true));
            _downloadTab.GetComponentInChildren<Text>().fontSize = 25;
            _downloadPage = Node(_card, "downloads", 0, 0, 1100, 800);
            Label(_downloadPage, "按需下载", -339, 224, 350, 48, 32, DarkInk, TextAnchor.MiddleLeft);
            _totalLabel = Label(_downloadPage, "", 240, 224, 540, 46, 25, JadeInk, TextAnchor.MiddleRight);
            _packRows = new DownloadRow[Packs.Length];
            for (int i = 0; i < Packs.Length; i++)
            {
                int index = i;
                var pack = Packs[i];
                var row = Node(_downloadPage, pack.Key, 0, 132 - i * 122, 1038, 112);
                Draw(row, Ink.Paper, 0, 0, 1038, 112);
                Draw(row, pack.Icon, -446, 0, 64, 64);
                Label(row, pack.Title, -198, 22, 350, 58, 31, DarkInk, TextAnchor.MiddleLeft);
                var item = new DownloadRow();
                _packRows[i] = item;
                item.Note = Label(row, pack.Note, -141, -22, 464, 40, 24, JadeInk, TextAnchor.MiddleLeft);
                item.Size = Label(row, "", 126, 0, 218, 48, 26, DarkInk, TextAnchor.MiddleRight);
                item.Track = Draw(row, Ink.Track, -176, -22, 382, 34);
                item.Fill = Draw(row, Ink.Track, -176, -22, 382, 34);
                item.Fill.Configure(Ink.Track, true);
                item.Action = Pick(row, "download", "下载", 383, 0, 200, 66, () => StartPack(index));
                item.Caption = item.Action.GetComponentInChildren<Text>();
                item.Arrow = Draw(item.Action.transform, Ink.DownloadArrow, -47, 0, 16, 16);
                item.Done = Draw(row, Ink.DownloadDone, 330, 0, 14, 14);
            }
            Label(_downloadPage, "远征和主线剧情已内置", -284, -342, 454, 46, 24, DarkInk, TextAnchor.MiddleLeft);
            _managePacks = Pick(_downloadPage, "managePacks", "资源管理", 130, -342, 210, 64, () => GameDownloads.Manage());
            _allPacks = Pick(_downloadPage, "allPacks", "全部下载", 386, -342, 244, 64, () => StartPack(Packs.Length));
            _allPacks.Configure(Ink.Gold);
            _allPacks.GetComponentInChildren<Text>().rectTransform.anchoredPosition = new Vector2(21, 0);
            Draw(_allPacks.transform, Ink.DownloadArrow, -65, 0, 12, 12).color = DarkInk;
        }

        /// <summary>只在切页、操作结束和管理窗口回执时读本地文件。</summary>
        private void RefreshDownloads()
        {
            if (_downloadPage == null || !_downloadPage.gameObject.activeSelf)
            {
                return;
            }
            long total = RevBundleGroups.TotalBytes(null);
            long left = RevBundleGroups.MissingBytes(null);
            _totalLabel.text = $"已下载  {(total-left)/1000000f:F2} / {total/1000000f:F2} MB";
            for (int i = 0; i < Packs.Length; i++)
            {
                var row = _packRows[i];
                bool active = i == _downloadIndex;
                bool done = !active && RevBundleGroups.MissingBytes(Packs[i].Key) == 0;
                row.Note.gameObject.SetActive(!active);
                row.Track.gameObject.SetActive(active);
                row.Fill.gameObject.SetActive(active);
                row.Size.text = $"{RevBundleGroups.TotalBytes(Packs[i].Key)/1000000f:F2} MB";
                row.Action.GetComponent<Button>().interactable = !done && (_downloadIndex < 0 || active);
                row.Action.enabled = !done;
                row.Arrow.gameObject.SetActive(!done && !active);
                row.Done.gameObject.SetActive(done);
                row.Caption.text = done ? "已下载" : active ? "取消" : "下载";
                row.Caption.rectTransform.anchoredPosition = new Vector2(active ? 0 : 24, 0);
                row.Caption.color = done ? JadeInk : DarkInk;
            }
            bool all = _downloadIndex == Packs.Length;
            _managePacks.GetComponent<Button>().interactable = _downloadIndex < 0;
            _allPacks.GetComponent<Button>().interactable = all || (_downloadIndex < 0 && left > 0);
            _allPacks.GetComponentInChildren<Text>().text = all ? "取消下载" : left == 0 ? "已全部下载" : "全部下载";
        }

        /// <summary>重复点击当前下载按钮表示取消，其余入口等待本次完成。</summary>
        private void StartPack(int index)
        {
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
                if (this != null && IsOpened && !_cancelDownload)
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
