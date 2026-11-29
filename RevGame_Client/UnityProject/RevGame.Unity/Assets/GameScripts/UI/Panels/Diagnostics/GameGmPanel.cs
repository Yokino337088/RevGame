using Revolution;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#endif

namespace RevGame.UI
{
    /// <summary>测试包的运行时指令面板。编辑器与测试包共用 RevGM，正式包的预制体引用只保留空组件。</summary>
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
    [RevUIPanel("Res/RevGameTest", RevUILayer.Top, ExclusiveGroup = "Test.GM", Mask = RevUIMaskMode.ClickBlock,
        CacheMode = RevUICacheMode.DestroyOnClose, InBackStack = false)]
#endif
    public sealed partial class GameGmPanel : RevUIPanel
    {
        /// <summary>先登记安全区内容容器，首屏等待字体就绪后再布置目录、输入和回执。</summary>
        protected override void OnBindView()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            // 底层背景随窗口铺满，点击拦截由 Revolution 的弹窗遮罩管理。
            Surface((RectTransform)transform, new Color(.02f, .05f, .035f, .55f), false);
            _frame = Node(transform, "Frame", 0, 0, 0, 0);
            _frame.gameObject.AddComponent<RevUIAdaptiveLayout>()
                .Configure(RevUIAdaptiveLayoutMode.FitDesignFrame, GameBattleLayout.DesignResolution);
#endif
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>目录和结果共用已经打入游戏 AB 的中文字体，面板释放时也归还租约。</summary>
        private RevResLease _fontLease;
        /// <summary>仅实例化视口里的指令行，关窗时停止滚动订阅。</summary>
        private RevUIVirtualList<RevGMCommand> _rows;
        /// <summary>当前选中的注册项，始终按其完整名称执行。</summary>
        private RevGMCommand _selected;
        /// <summary>记录已经按过第一次确认的完整命令行，任何参数变化都会使其失效。</summary>
        private string _confirmedLine;

        /// <summary>在 Revolution 提交面板及遮罩之前加载中文字体、建好实际控件。</summary>
        protected override async RevTask<bool> PrepareFirstScreenAsync(RevCancellationToken token)
        {
            _fontLease = RevResManager.LoadOwnedAsync("Fonts/CJK", "NotoSansCJKsc-Bold", typeof(Font), nameof(GameGmPanel), group: RevResGroup.UI);
            while (_fontLease.Handle.IsLoading)
            {
                await RevTaskScheduler.NextFrame();
                if (token.IsCancelled)
                {
                    return false;
                }
            }
            Font font = _fontLease.Handle.Content as Font;
            if (token.IsCancelled || font == null)
            {
                return false;
            }
            // 互斥面板的 OnOpen 先于首屏准备。等字体到位、控件建完后再写第一帧的目录和回执。
            BuildLayout(font);
            Filter();
            Select(null);
            SetOutput("等待执行", "执行回执会显示在这里。", Muted);
            return true;
        }

        /// <summary>用名称、模块和说明匹配每个搜索词。隐藏项可用完整名称定向查找。</summary>
        private void Filter()
        {
            string query = _search.text.Trim();
            string[] terms = query.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            RevGMCommand[] matches = RevGM.Commands
                .Where(command => command.IsHidden
                    ? string.Equals(command.Name, query, StringComparison.OrdinalIgnoreCase)
                    : terms.All(term => command.Name.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        (command.Description ?? string.Empty).IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0))
                .OrderBy(command => command.Name, StringComparer.Ordinal)
                .ToArray();
            _rows.SetItems(matches);
            _count.text = matches.Length == 0 ? "没有匹配的指令" : matches.Length + " 条指令";
        }

        /// <summary>将可见行绑定到当次指令。滚动回收时卸掉监听，迟到点击也不能选中其它行。</summary>
        private Action BindCommand(RevUIVirtualRow row, RevGMCommand command)
        {
            Button button = row.Root.GetComponent<Button>();
            row.Root.name = "command" + row.Index;
            row.Root.Find("Name").GetComponent<Text>().text = command.Name;
            row.Root.Find("Description").GetComponent<Text>().text = command.Description;
            int version = row.BindingVersion;
            UnityEngine.Events.UnityAction onClick = () =>
            {
                if (row.IsCurrent(version))
                {
                    Select(command);
                }
            };
            button.onClick.AddListener(onClick);
            return () => button.onClick.RemoveListener(onClick);
        }

        /// <summary>用真实注册项更新说明和参数帮助。选另一条指令时清除上一条的参数及确认。</summary>
        private void Select(RevGMCommand command)
        {
            _selected = command;
            _selectedName.text = command?.Name ?? "选择一条指令";
            _description.text = command?.Description ?? "点击左侧指令查看用途、参数和默认值。";
            _signature.text = command == null ? "" : string.Join("   ", command.Args.Select(arg => arg.Describe()));
            _arguments.SetTextWithoutNotify(string.Empty);
            _arguments.interactable = command != null;
            _execute.interactable = command != null;
            ClearConfirmation();
        }

        /// <summary>只有选中的完整命令名才能执行。高危项要求在原命令行不变时点击第二次。</summary>
        private void Execute()
        {
            if (_selected == null)
            {
                return;
            }
            string line = (_selected.Name + " " + _arguments.text).TrimEnd();
            if (_selected.IsHighRisk && _confirmedLine != line)
            {
                _confirmedLine = line;
                _executeLabel.text = "确认执行";
                SetOutput("请确认", line, Gold);
                return;
            }
            ClearConfirmation();
            RevGMResult result = RevGM.Execute(line);
            if (this != null && IsOpened)
            {
                string title = result.Success ? "执行成功" : "执行失败";
                SetOutput(title + $"  ·  {result.ElapsedMs:0.0} ms", result.Message, result.Success ? Mint : Error);
            }
        }

        /// <summary>编辑参数、换指令或执行完成后恢复普通执行状态。</summary>
        private void ClearConfirmation()
        {
            _confirmedLine = null;
            _executeLabel.text = "执行";
        }

        /// <summary>用可滚动的纯文本回执展示业务结果，每次执行后从第一行开始读。</summary>
        private void SetOutput(string title, string message, Color color)
        {
            _resultTitle.text = title;
            _resultTitle.color = color;
            _result.text = message ?? string.Empty;
            _output.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Max(_result.preferredHeight + 16f, _output.viewport.rect.height));
            _output.StopMovement();
            _output.verticalNormalizedPosition = 1f;
        }

        /// <summary>收起移动端键盘，避免失去面板后仍保留旧输入焦点。</summary>
        protected override void OnClose()
        {
            _search?.DeactivateInputField();
            _arguments?.DeactivateInputField();
            var selected = EventSystem.current?.currentSelectedGameObject;
            if (selected != null && selected.transform.IsChildOf(transform))
            {
                EventSystem.current.SetSelectedGameObject(null);
            }
        }

        /// <summary>关窗、切场或首屏取消统一回收列表和字体。</summary>
        protected override void OnRelease()
        {
            _rows?.Dispose();
            _rows = null;
            _fontLease?.Dispose();
            _fontLease = null;
        }

        /// <summary>供自动化读取实际控件的结果，用于验证从搜索、选行到提交的面板路径。</summary>
        public object GetTestState()
        {
            return new Dictionary<string, object>
            {
                ["visible"] = IsOpened,
                ["matches"] = _rows?.Count ?? 0,
                ["selected"] = _selected?.Name ?? string.Empty,
                ["result"] = _result?.text ?? string.Empty,
                ["confirmation"] = _confirmedLine != null
            };
        }
#endif
    }
}
