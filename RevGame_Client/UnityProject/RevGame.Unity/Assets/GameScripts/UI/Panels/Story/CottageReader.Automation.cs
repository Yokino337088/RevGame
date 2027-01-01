#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System.Collections.Generic;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>开发态小屋入口。操作按页面许可执行，查询仅取当前会话，不预加载任何额外资源。</summary>
    internal sealed partial class CottageReader
    {
        /// <summary>节点名包括当前覆盖层，旧节点的迟到操作不能穿透目录或笔记。</summary>
        private string ReaderNode => $"{Num + 1:00}-{Page + 1:00}-{Step}" + (Over.Length > 0 ? "-" + Over : "");

        /// <summary>可选的节点校验通过后，走和点击同一条命令分派。</summary>
        internal bool TryActionForTest(string action, string expectedNode)
        {
            return (string.IsNullOrEmpty(expectedNode) || expectedNode == ReaderNode) && TryAct(action);
        }

        /// <summary>按读者看到的编号定位正文。仍须等讲板、背景和控件都准备好才可继续。</summary>
        internal bool TryPageForTest(int lesson, int page)
        {
            if (!_ready || _closed || !ValidPage(lesson - 1, page - 1))
            {
                return false;
            }
            TurnDemo = -1;
            ShowAsync(Reading(lesson - 1, page - 1)).Forget();
            return true;
        }

        /// <summary>区分已接单、素材就绪和已揭幕，从当前视图读取实际背景及角色引用。</summary>
        internal void DescribeForTest(Dictionary<string, object> state)
        {
            bool visible = _ready && !_flow.IsTransitioning && _sheet != null && _sheet.gameObject.activeInHierarchy;
            state["frameReady"] = visible;
            state["stageReady"] = _ready;
            state["pending"] = !_ready || _flow.IsTransitioning;
            if (!_ready)
            {
                return;
            }
            var actor = _sheet.Find("Yaya")?.GetComponent<Image>();
            state["nodeId"] = ReaderNode;
            state["nodeKind"] = Over.Length > 0 ? Over : Step;
            state["visibleDialogue"] = Over.Length == 0 && (Step == "read" || Step == "explain" || Step == "quiz") ? Speech() : "";
            state["visibleSpeaker"] = actor == null ? "" : "鸦鸦";
            state["textComplete"] = visible;
            state["backgroundSprite"] = _scenery.texture?.name;
            state["leftSprite"] = actor?.sprite?.name;
            state["lesson"] = Num + 1;
            state["page"] = Page + 1;
            state["pages"] = Current.pages.Length;
            state["board"] = _boardName;
            state["answer"] = Answer;
            state["automatic"] = Auto;
            state["saved"] = HasSave;
            state["turnDemo"] = TurnDemo;
            // 状态查询不触发外链，也不读取系统剪贴板。
            if (Step == "end" && Over.Length == 0)
            {
                state["repository"] = ProjectOpenSourcePanel.RepositoryUrl;
                state["qqGroup"] = ProjectOpenSourcePanel.GroupNumber;
                state["contactTip"] = _contactTip.text;
            }
            state["reader"] = $"page={Num + 1}/{Page + 1}, count={Current.pages.Length}, bg={_backgroundName}, board={_boardName}, "
                + $"auto={Auto}, saved={HasSave}, answer={Answer}, frame={TurnDemo}, device={Device}, heat={Heat}, "
                + $"choice={Quality}/{Effects}, actual={ActiveQuality}/{ActiveEffects}, "
                + $"switches={Enabled(0)}/{Enabled(1)}/{Enabled(2)}/{Enabled(3)}/{Enabled(4)}";
            if (!string.IsNullOrEmpty(_pageError))
            {
                state["error"] = _pageError;
            }
        }
    }
}
#endif
