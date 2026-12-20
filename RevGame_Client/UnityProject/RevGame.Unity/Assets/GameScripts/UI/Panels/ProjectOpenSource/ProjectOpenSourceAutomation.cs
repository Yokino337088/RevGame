#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Collections.Generic;
using RevGame.Automation;
using RevGame.Services;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>项目书回归使用真实大厅按钮、书角和剪贴板。隔离 Play 只记录外部跳转目标。</summary>
    public static class ProjectOpenSourceAutomation
    {
        /// <summary>空状态使用的固定文字或标识。</summary>
        private const string Empty = "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}";
        /// <summary>保存所有者，供项目开源书读取。</summary>
        private static readonly object Owner = new object();
        /// <summary>保存拖拽输入，供项目开源书读取。</summary>
        private static readonly GameBookDragInput DragInput = new GameBookDragInput();
        /// <summary>跟踪项目开源书的预览联动是否成立。</summary>
        private static bool _previewLinks;
        /// <summary>保存上一个剪贴板，供项目开源书读取。</summary>
        private static string _previousClipboard;
        /// <summary>保存上次地址，供项目开源书读取。</summary>
        private static string _lastUrl;

        /// <summary>集中保存预览参数所需的数据，供项目开源书在入口或结果中传递。</summary>
        [Serializable]
        private sealed class PreviewArgs
        {
            /// <summary>跟踪项目开源书的已启用是否成立。</summary>
            public bool enabled;
        }

        /// <summary>将本模块的处理入口登记到对应服务。</summary>
        public static void Register()
        {
            RevRuntimeAutomation.Register("project-book.state", "读取项目书当前页、转场、按钮和链接回执",
                Empty, _ => State(), readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("project-book.drag", "隔离 Play 通过书角发送真实拖曳并按需松手",
                GameBookDragInput.Schema, json =>
                {
                    RequireIsolated();
                    DragInput.Send(RevUI.Get<ProjectOpenSourcePanel>(), json);
                    return State();
                }, owner: Owner);
            RevRuntimeAutomation.Register("project-book.preview-links", "隔离 Play 捕获跳转地址，并在结束时归还原文本剪贴板",
                "{\"type\":\"object\",\"properties\":{\"enabled\":{\"type\":\"boolean\"}},\"required\":[\"enabled\"],\"additionalProperties\":false}",
                json =>
                {
                    RequireIsolated();
                    bool enabled = JsonUtility.FromJson<PreviewArgs>(json).enabled;
                    if (enabled && !_previewLinks)
                    {
                        _previousClipboard = GUIUtility.systemCopyBuffer;
                        _previewLinks = true;
                    }
                    else if (!enabled)
                    {
                        ResetPreview();
                    }
                    return State();
                }, owner: Owner);
        }

        /// <summary>撤销本模块登记的处理入口。</summary>
        public static void Unregister()
        {
            ResetPreview();
            RevRuntimeAutomation.UnregisterAllOf(Owner);
        }

        /// <summary>记录外部发射。</summary>
        internal static bool RecordExternalLaunch(string url)
        {
            if (!_previewLinks)
            {
                return false;
            }
            _lastUrl = url;
            return true;
        }

        /// <summary>复位预览。</summary>
        private static void ResetPreview()
        {
            DragInput.Reset();
            if (_previewLinks && IsTestCopy(GUIUtility.systemCopyBuffer))
            {
                GUIUtility.systemCopyBuffer = _previousClipboard;
            }
            _previewLinks = false;
            _previousClipboard = null;
            _lastUrl = null;
        }

        /// <summary>判断测试复制条件是否成立，供项目开源书决定后续分支。</summary>
        private static bool IsTestCopy(string clipboard)
        {
            return clipboard == ProjectOpenSourcePanel.RepositoryUrl || clipboard == ProjectOpenSourcePanel.GroupNumber;
        }

        /// <summary>执行要求隔离，处理本次项目开源书操作。</summary>
        private static void RequireIsolated()
        {
            if (!RevServices.GetRequired<StoryProgress>().IsIsolated)
            {
                throw new InvalidOperationException("项目书输入验收需要隔离 Play");
            }
        }

        /// <summary>汇总项目开源书当前可观察的状态，供诊断或显示读取。</summary>
        private static Dictionary<string, object> State()
        {
            var book = UnityEngine.Object.FindObjectOfType<ProjectOpenSourcePanel>();
            var home = RevUI.Get<HomePanel>();
            var entry = home == null ? null : home.transform.Find("btnProjectOpenSource");
            string clipboard = _previewLinks ? GUIUtility.systemCopyBuffer : null;
            bool bundleMode = true;
#if UNITY_EDITOR
            bundleMode = RevResBootstrap.UseABInEditor;
#endif
            return new Dictionary<string, object>
            {
                ["book"] = book == null ? null : book.Inspect(),
                ["abMode"] = bundleMode,
                ["previewLinks"] = _previewLinks,
                ["externalUrl"] = _lastUrl,
                ["copiedRepository"] = clipboard == ProjectOpenSourcePanel.RepositoryUrl,
                ["copiedGroup"] = clipboard == ProjectOpenSourcePanel.GroupNumber,
                ["entrySpriteShared"] = entry != null && entry.GetComponent<Button>().image?.sprite != null &&
                    entry.GetComponent<Button>().image.sprite == home.transform.Find("btnEndless").GetComponent<Button>().image?.sprite,
                ["entryBelowQuit"] = entry is RectTransform entryRect
                    && entryRect.anchorMax.y < ((RectTransform)home.transform.Find("btnQuit")).anchorMin.y,
                ["entrySecondary"] = entry != null && entry.localScale.x < home.transform.Find("btnEndless").localScale.x
            };
        }
    }

    /// <summary>集中处理工程项目开源面板，供项目开源书调用。</summary>
    public sealed partial class ProjectOpenSourcePanel
    {
        /// <summary>观察实际纸面、入场页数及按钮，不改动播放和阅读状态。</summary>
        internal Dictionary<string, object> Inspect()
        {
            return new Dictionary<string, object>
            {
                ["page"] = _page + 1,
                ["phase"] = _phase.ToString(),
                ["curl"] = _amount,
                ["coverVisible"] = _opening.CoverVisible || _cover.gameObject.activeSelf,
                ["coverProgress"] = _coverMaterial.GetFloat(Progress),
                ["entrance"] = _opening.Inspect(),
                ["previousVisible"] = _previous.gameObject.activeSelf,
                ["nextVisible"] = _next.gameObject.activeSelf,
                ["authorText"] = _authorBody.text + _rightColumn?.text,
                ["authorTextHeight"] = _authorBody.preferredHeight,
                ["authorViewportHeight"] = _authorScroll.viewport.rect.height,
                ["authorBodyHeight"] = _authorBody.rectTransform.rect.height,
                ["notice"] = _notice.text,
                ["skinsPacked"] = ((Image)_next.targetGraphic).sprite.packed && ((Image)_previous.targetGraphic).sprite.packed,
                ["shader"] = _paperMaterial.shader.name
            };
        }
    }
}
#endif
