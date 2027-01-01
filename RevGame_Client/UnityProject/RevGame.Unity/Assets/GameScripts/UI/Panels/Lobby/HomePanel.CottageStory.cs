using DG.Tweening;
using RevGame.Core;
using RevGame.Flow;
using RevGame.Services;
using Revolution;
using Revolution.Gal;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>本部分集中实现大厅面板中的小屋剧情相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class HomePanel
    {
        /// <summary>保存小屋剧情，供大厅读取。</summary>
        private UnityEngine.UI.Button _cottageStory;
        /// <summary>大厅场景或预制体中用于小屋剧情角标的节点。</summary>
        private Transform _cottageStoryBadge;
        /// <summary>保存小屋剧情提示，供大厅读取。</summary>
        private CanvasGroup _cottageStoryTip;
        /// <summary>保存小屋剧情提示补间动画的动画引用，供大厅停止或替换本次播放。</summary>
        private Tween _cottageStoryTipTween;

        /// <summary>绑定小屋剧情，并在默认直进大厅的浏览器版提供序章和教学回看入口。</summary>
        private void BindCottageStoryEntry()
        {
            var entry = transform.Find("btnCottageStory");
            if (entry == null)
            {
                return;
            }
            _cottageStory = entry.GetComponent<UnityEngine.UI.Button>();
            _cottageStory.onClick.AddListener(OpenCottageStory);
            _cottageStoryBadge = entry.Find("Unread");
            _cottageStoryTip = transform.Find("CottageStoryTip")?.GetComponent<CanvasGroup>();
            if (Consts.ContentOpenByDefault)
            {
                CreateBrowserStoryButton("btnReplayOpening", "回看序章", 1, () => RevServices.GetRequired<GameFlow>().ReplayOpeningStory());
                CreateBrowserStoryButton("btnReplayTutorial", "重玩教学", 2, () => RevServices.GetRequired<GameFlow>().ReplayTutorial());
            }
        }

        /// <summary>沿大厅底边复用小屋入口样式，按钮及监听与大厅面板一起释放。</summary>
        private void CreateBrowserStoryButton(string name, string title, int slot, UnityAction onClick)
        {
            var source = (RectTransform)_cottageStory.transform;
            var rect = Instantiate(source, source.parent);
            rect.name = name;
            // 保持原锚点，使用设计坐标在现有按钮右侧排列。它们同样交给大厅安全区适配。
            rect.anchoredPosition = source.anchoredPosition + Vector2.right * slot * (source.sizeDelta.x + 20f);
            var badge = rect.Find("Unread");
            if (badge != null)
            {
                badge.gameObject.SetActive(false);
            }
            rect.GetComponentInChildren<Text>().text = title;
            var button = rect.GetComponent<Button>();
            // 克隆仅复用画面，点击进入对应的正式重玩入口。
            button.onClick = new Button.ButtonClickedEvent();
            // 编辑器只预览布局，空动作不创建监听，也不会触及运行时服务。
            if (onClick == null)
            {
                return;
            }
            button.onClick.AddListener(() =>
            {
                if (!_openingBook && !IsCovered)
                {
                    onClick();
                }
            });
        }

        /// <summary>刷新小屋剧情入口。</summary>
        private void RefreshCottageStoryEntry()
        {
            if (_cottageStoryBadge != null)
            {
                _cottageStoryBadge.gameObject.SetActive(RevServices.GetRequired<YayaMemoryProgress>().IsCottageStoryUnread);
            }
        }

        /// <summary>保留原有通关和预览许可，只有新的小屋讲稿首屏实际展示后才清掉红点。</summary>
        private void OpenCottageStory()
        {
            var flow = RevServices.GetRequired<GameFlow>();
            if (_openingBook || IsCovered || flow.IsGameplayBlocked || flow.Screen != GameScreen.Home)
            {
                return;
            }
            var progress = RevServices.GetRequired<YayaMemoryProgress>();
            if (!progress.IsCottageStoryUnlocked)
            {
                ShowCottageStoryTip();
                return;
            }
            HideCottageStoryTip();
            EnterCottageStoryAsync(flow, progress).Forget();
        }

        /// <summary>小屋沿用独立场景和分包门禁。编辑器预览和隔离测试只保存会话内书签。</summary>
        private static async RevTask EnterCottageStoryAsync(GameFlow flow, YayaMemoryProgress progress)
        {
            RevGalOptions options = null;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            if (progress.IsCottageStoryPreviewOnly || RevServices.GetRequired<StoryProgress>().IsIsolated)
            {
                options = GameFlow.CreateGalPreviewOptions(false);
            }
#endif
            if (await flow.OpenGalAsync(GameFlow.CottageStoryPath, options))
            {
                progress.MarkCottageStoryVisited();
            }
        }

        /// <summary>显示小屋剧情提示。</summary>
        private void ShowCottageStoryTip()
        {
            if (_cottageStoryTip == null)
            {
                return;
            }
            HideCottageStoryTip();
            _cottageStoryTip.alpha = 0f;
            _cottageStoryTip.gameObject.SetActive(true);
            _cottageStoryTipTween = DOTween.Sequence().SetUpdate(true).SetRecyclable(false)
                .Append(_cottageStoryTip.DOFade(1f, .16f)).AppendInterval(2.4f)
                .Append(_cottageStoryTip.DOFade(0f, .22f)).OnComplete(() =>
                {
                    _cottageStoryTipTween = null;
                    _cottageStoryTip.gameObject.SetActive(false);
                });
        }

        /// <summary>隐藏小屋剧情提示。</summary>
        private void HideCottageStoryTip()
        {
            _cottageStoryTipTween?.Kill();
            _cottageStoryTipTween = null;
            if (_cottageStoryTip != null)
            {
                _cottageStoryTip.gameObject.SetActive(false);
            }
        }
    }
}
