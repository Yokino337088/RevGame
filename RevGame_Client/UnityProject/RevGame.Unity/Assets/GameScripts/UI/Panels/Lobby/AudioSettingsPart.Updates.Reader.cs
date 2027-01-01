using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;
using Ink = RevGame.UI.SettingsInk.Style;

namespace RevGame.UI
{
    /// <summary>设置页的通用阅读区域。只在首次打开时创建固定数量的控件，翻页不为每个资源包创建游戏对象。</summary>
    public abstract partial class AudioSettingsPart
    {
        /// <summary>设计高度可容纳标题和九行正文，最下一行仍在页脚分隔线上方。</summary>
        private const int VersionLines = 9;
        /// <summary>按每个汉字两个单位估算换行，保留显示完整物理包名所需的横向空间。</summary>
        private const int VersionColumns = 64;
        /// <summary>只读内容容器，返回版本或维护页时隐藏。</summary>
        private RectTransform _versionReader;
        /// <summary>说明、资源明细和历史共用的阅读标题。</summary>
        private Text _readerHeading;
        /// <summary>当前显示的页号和总页数，从 1 开始展示。</summary>
        private Text _readerCount;
        /// <summary>始终仅持有一页正文，翻页替换文本即可。</summary>
        private readonly Text[] _readerRows = new Text[VersionLines];
        /// <summary>本次打开时一次切分好的内容，关闭时放开引用。</summary>
        private string[] _readingLines = Array.Empty<string>();
        /// <summary>当前页下标，负数表示不在阅读界面。</summary>
        private int _readingPage = -1;
        /// <summary>实际落屏的页码。进度或状态重绘同一页时保持文字稳定。</summary>
        private int _shownReaderPage = -1;
        /// <summary>阅读内容绑定的检查代次，新的版本操作不能沿用旧说明。</summary>
        private int _readingRequest;

        /// <summary>用同一张设置底板承载长文本，避免说明文字遮住版本号或确认按钮。</summary>
        private void BuildVersionReader()
        {
            _versionReader = Node(_updatePage, "updateReader", 0, 0, 1080, 790);
            Draw(_versionReader, Ink.Paper, 0, -43, 1038, 454);
            _readerHeading = Label(_versionReader, "", -134, 147, 686, 48, 29, DarkInk, TextAnchor.MiddleLeft);
            _readerCount = Label(_versionReader, "", 351, 147, 252, 44, 24, JadeInk, TextAnchor.MiddleRight);
            for (int i = 0; i < VersionLines; i++)
            {
                var row = Label(_versionReader, "", 0, 101 - 41 * i, 954, 39, 23, DarkInk, TextAnchor.MiddleLeft);
                row.supportRichText = false;
                row.resizeTextForBestFit = true;
                row.resizeTextMinSize = 18;
                row.resizeTextMaxSize = 23;
                _readerRows[i] = row;
            }
        }

        /// <summary>变更明细和当前版修复清单分别读取，不把远端目标当成本机文件状态。</summary>
        private void ReadUpdateDetails()
        {
            if (_updates == null || _updates.Busy)
            {
                return;
            }
            string title = _maintaining ? "资源维护明细" : _updates.HasChanges ? "更新明细" : "版本说明";
            OpenVersionReader(title, _updates.ChangeDetails(_maintaining));
        }

        /// <summary>每次点击只整理一次文本，不在按帧刷新或下载进度回调中生成文件列表。</summary>
        private void OpenVersionReader(string title, string text)
        {
            if (_updates == null || _updates.Busy)
            {
                return;
            }
            if (_versionReader == null)
            {
                BuildVersionReader();
            }
            var rows = new List<string>();
            foreach (var line in text.Replace('\t', ' ').Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                SplitVersionRow(line, rows);
            }
            if (rows.Count == 0)
            {
                rows.Add("暂无内容。");
            }
            _readingRequest = _updates.OperationId;
            _readingLines = rows.ToArray();
            _readerHeading.text = title;
            _readingPage = 0;
            _shownReaderPage = -1;
            _versionReader.gameObject.SetActive(true);
            RefreshUpdatePage();
        }

        /// <summary>ASCII 包名比汉字窄，尽量在同一行保留完整名称。组合字符或代理对按文字元素一起移动。</summary>
        private static void SplitVersionRow(string line, List<string> rows)
        {
            int start = 0;
            int width = 0;
            foreach (int index in StringInfo.ParseCombiningCharacters(line))
            {
                char c = line[index];
                int units = c < 128 && c != 'm' && c != 'w' && !(c >= 'A' && c <= 'Z') ? 1 : 2;
                if (width + units > VersionColumns)
                {
                    rows.Add(line.Substring(start, index - start));
                    start = index;
                    width = 0;
                }
                width += units;
            }
            rows.Add(line.Substring(start));
        }

        /// <summary>始终从当前页切片读取，最后一页空行必须清空，不能把前一页多余的包名留在屏幕上。</summary>
        private void RefreshVersionReader()
        {
            int pages = Math.Max(1, (_readingLines.Length + VersionLines - 1) / VersionLines);
            _readingPage = Mathf.Clamp(_readingPage, 0, pages - 1);
            _readerCount.text = $"第 {_readingPage + 1} / {pages} 页";
            int first = _readingPage * VersionLines;
            for (int i = 0; i < VersionLines; i++)
            {
                _readerRows[i].text = first + i < _readingLines.Length ? _readingLines[first + i] : string.Empty;
            }
            VersionButton(_historyAction, "第一页", _readingPage > 0);
            VersionButton(_rollbackAction, "上一页", _readingPage > 0);
            VersionButton(_restoreAction, "下一页", _readingPage + 1 < pages);
            VersionButton(_updateAction, _maintaining ? "返回维护" : "返回版本", true);
            if (_shownReaderPage != _readingPage)
            {
                _shownReaderPage = _readingPage;
                RevealSettings(_versionReader, "list");
            }
        }

        /// <summary>离开阅读或请求代次改变后立即撤销旧列表，隐藏的控件不会响应过时内容。</summary>
        private void CloseVersionReader()
        {
            if (_readingPage < 0)
            {
                return;
            }
            _readingPage = -1;
            _readingLines = Array.Empty<string>();
            if (_versionReader != null)
            {
                _versionReader.gameObject.SetActive(false);
            }
        }
    }
}
