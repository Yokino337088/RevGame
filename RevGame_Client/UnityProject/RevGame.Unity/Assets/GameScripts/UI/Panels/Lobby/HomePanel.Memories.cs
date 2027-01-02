using System;
using DG.Tweening;
using RevGame.Core;
using RevGame.Flow;
using RevGame.Services;
using RevGame.View;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>本部分集中实现大厅面板中的收藏相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class HomePanel
    {
        /// <summary>预制体中 btnMemories/Unread 对应的收藏角标节点，由面板在绑定阶段取得。</summary>
        [RevBind("btnMemories/Unread")] private Image _memoryBadge;
        /// <summary>预制体中 btnMemories/Halo 对应的收藏光环节点，由面板在绑定阶段取得。</summary>
        [RevBind("btnMemories/Halo")] private Image _memoryHalo;
        /// <summary>预制体中 MemorySpeech 对应的收藏对话气泡节点，由面板在绑定阶段取得。</summary>
        [RevBind("MemorySpeech")] private CanvasGroup _memorySpeech;

        /// <summary>保存收藏脉冲的动画引用，供大厅停止或替换本次播放。</summary>
        private Tween _memoryPulse;
        /// <summary>保存收藏对话气泡补间动画的动画引用，供大厅停止或替换本次播放。</summary>
        private Tween _memorySpeechTween;
        /// <summary>保存收藏大厅，供大厅读取。</summary>
        private LobbySceneView _memoryLobby;
        /// <summary>只借用大厅根节点的显示透明度。输入、子控件生命周期和布局继续由框架持有。</summary>
        private CanvasGroup _coveredInk;
        /// <summary>只有本次实际提交过隐藏时才有权恢复。</summary>
        private bool _inkSuspended;
#if UNITY_EDITOR_WIN
        /// <summary>仅供编辑器短时绘制对照读取本次遮挡的持有者。</summary>
        internal CanvasGroup SuspendedInk => _inkSuspended ? _coveredInk : null;
#endif

        /// <summary>全屏背景已经落稳且框架已拦截大厅输入时，跳过被完全遮住的大厅图元。</summary>
        internal bool SuspendCoveredInk()
        {
            if (!IsOpened || !IsCovered)
            {
                return false;
            }
            if (_coveredInk == null && !TryGetComponent(out _coveredInk))
            {
                _coveredInk = gameObject.AddComponent<CanvasGroup>();
            }
            if (_coveredInk.alpha != 1f)
            {
                return false;
            }
            _coveredInk.alpha = 0f;
            _inkSuspended = true;
            return true;
        }

        /// <summary>恢复本次隐藏的按钮和标题，不覆盖其他表现后来写入的淡入淡出。</summary>
        internal void ResumeCoveredInk()
        {
            if (_inkSuspended && _coveredInk != null && _coveredInk.alpha == 0f)
            {
                _coveredInk.alpha = 1f;
            }
            _inkSuspended = false;
        }
        /// <summary>保存播过未读，供大厅读取。</summary>
        private int _spokenUnread;
        /// <summary>跟踪大厅的开场书本是否成立。</summary>
        private bool _openingBook;

        /// <summary>大厅主题曲使用已有音乐包中的逻辑名称。</summary>
        internal const string LobbyMusicName = "MainTheme";
        /// <summary>只持有本次打开大厅的播放请求，避免迟到的关闭回调停止下一首曲目。</summary>
        private RevSoundHandle _lobbyMusic;

        /// <summary>打开大厅时循环播放主题曲，并装配收藏提示与本轮入口预热。</summary>
        protected override void OnOpen()
        {
            if (_lobbyMusic.IsEmpty)
            {
                _lobbyMusic = RevSound.PlayBgm(LobbyMusicName, fadeSeconds: 0.6f, volume: GameAudioSettings.MusicBaseVolume);
            }
            _spokenUnread = 0;
            _memoryLobby = FindObjectOfType<LobbySceneView>();
            var memory = CreateStateBinding(RevServices.GetRequired<YayaMemoryProgress>().Model);
            memory.Bind(flags => flags, _ => OnMemoryProgressChanged());
            RefreshMemoryEntry(true);
            RefreshCottageStoryEntry();
            _menuWarmup?.Dispose();
            _menuWarmup = new FrontPanelWarmup(this);
        }

        /// <summary>遮挡恢复时立即还原显示。半透明设置和确认框只沿用原来的提示规则。</summary>
        protected override void OnCovered(bool covered)
        {
            if (covered)
            {
                HideCottageStoryTip();
            }
            else
            {
                ResumeCoveredInk();
            }
            if (State == RevUIPanelState.Opened)
            {
                RefreshMemoryEntry(!covered);
            }
        }

        /// <summary>关闭大厅时先停止并释放主题曲，再清理提示及监听。被设置弹窗覆盖时保持播放。</summary>
        protected override void OnClose()
        {
            ResumeCoveredInk();
            _menuWarmup?.Dispose();
            _menuWarmup = null;
            AudioSettingsPart.ReleaseRetained(this);
            if (!_lobbyMusic.IsEmpty)
            {
                _lobbyMusic.Stop();
                _lobbyMusic = default;
                RevSound.Unload(LobbyMusicName);
            }
            _modeRequestVersion++;
            RestoreModeLabel();
            _modeError?.Dispose();
            _modeError = null;
            _quitPrompt?.Dispose();
            _quitPrompt = null;
            StopMemoryPulse();
            HideMemorySpeech();
            HideCottageStoryTip();
            _memoryLobby = null;
        }

        /// <summary>面板释放时归还自己持有的资源并解除绑定。</summary>
        protected override void OnRelease()
        {
            OnClose();
            if (_cottageStory != null)
            {
                _cottageStory.onClick.RemoveListener(OpenCottageStory);
            }
        }

        /// <summary>打开收藏书。</summary>
        [RevButtonClick("btnMemories")]
        private void OpenMemoryBook()
        {
            OpenLobbyBook<YayaMemoryBookPanel>(YayaMemoryBookPanel.ThemeAtlases).Forget();
        }

        /// <summary>打开工程书本。</summary>
        [RevButtonClick("btnProjectOpenSource")]
        private void OpenProjectBook()
        {
            OpenLobbyBook<ProjectOpenSourcePanel>(ProjectOpenSourcePanel.ThemeAtlases).Forget();
        }

        /// <summary>两个书本入口共享加载锁。按开窗票据等待完成，开书中途返回也会归还加载锁。</summary>
        private async RevTask OpenLobbyBook<TBook>(string[] atlases) where TBook : RevUIPanel
        {
            var flow = RevServices.GetRequired<GameFlow>();
            if (_openingBook || _loadingModeLabel != null || flow.IsGameplayBlocked || flow.Screen != GameScreen.Home)
            {
                return;
            }
            FrontFrameTrace.Mark("bookRequest");
            _openingBook = true;
            HideMemorySpeech();
            try
            {
                // 两本书分别准备专属内容，共享书页只下载一次。旧目录中开源页已随包内置。
                string group = typeof(TBook) == typeof(YayaMemoryBookPanel) ? "Memories" : "ProjectBook";
                if (RevBundleGroups.TotalBytes(group) > 0 && !await GameDownloads.RequireAsync(group))
                {
                    return;
                }
                if (this == null || !IsOpened || IsCovered || flow.Screen != GameScreen.Home)
                {
                    return;
                }
                var sprites = RevServices.GetRequired<GameSpriteAtlasService>();
                if (!sprites.HasReadyAtlases(atlases, GameSpriteAtlasService.BindingVersion))
                {
                    await sprites.PreloadAsync(atlases);
                }
                FrontFrameTrace.Mark("bookAtlases");
                if (this != null && State == RevUIPanelState.Opened && !IsCovered && !flow.IsGameplayBlocked && flow.Screen == GameScreen.Home)
                {
                    RevUIOpenTicket ticket = RevUI.OpenTracked<TBook>(deferAssembly: true);
                    // 合书可能发生在打开交付前。正常返回只结束本次请求，真正的失败保留框架给出的原因。
                    RevUIOpenStatus status = await ticket.WaitAsync();
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                    FrontPanelWarmup.Record(ticket);
#endif
                    if (status == RevUIOpenStatus.Failed)
                    {
                        RevLog.Error(typeof(TBook).Name + " 打开失败：" + ticket.Reason, "RevGame");
                    }
                }
            }
            catch (Exception error)
            {
                RevLog.Exception(error, typeof(TBook).Name + " 打开失败", "RevGame");
            }
            finally
            {
                _openingBook = false;
            }
        }

        /// <summary>在收藏位图完成提交后更新入口标识，不另起一次入场语音。</summary>
        private void OnMemoryProgressChanged()
        {
            RefreshMemoryEntry(false);
            RefreshCottageStoryEntry();
        }

        /// <summary>红点只跟随存档未阅位。鸦鸦在回到大厅或启动时提示一次。</summary>
        private void RefreshMemoryEntry(bool speak)
        {
            int unread = RevServices.GetRequired<YayaMemoryProgress>().Unread;
            _memoryBadge.gameObject.SetActive(unread != 0);
            _memoryHalo.gameObject.SetActive(unread != 0);
            if (unread == 0 || IsCovered)
            {
                StopMemoryPulse();
                HideMemorySpeech();
                return;
            }
            if (_memoryPulse == null)
            {
                _memoryHalo.rectTransform.localScale = Vector3.one;
                _memoryHalo.color = new Color(1f, .73f, .31f, .45f);
                _memoryPulse = DOTween.Sequence().SetUpdate(true).SetRecyclable(false)
                    .Append(_memoryHalo.rectTransform.DOScale(1.75f, .85f).SetEase(Ease.OutQuad))
                    .Join(_memoryHalo.DOFade(0f, .85f)).AppendInterval(.38f).SetLoops(-1);
            }
            if (speak && _spokenUnread != unread)
            {
                _spokenUnread = unread;
                ShowMemorySpeech();
            }
        }

        /// <summary>播放收藏提示。横向留在中栏，高度可随立绘站位调整，关闭面板时停止动画。</summary>
        private void ShowMemorySpeech()
        {
            HideMemorySpeech();
            _memorySpeech.gameObject.SetActive(true);
            if (_memoryLobby != null && _memoryLobby.TryGetYayaSpeechPoint(out Vector2 screen))
            {
                var rect = (RectTransform)_memorySpeech.transform;
                var parent = (RectTransform)rect.parent;
                var canvas = rect.GetComponentInParent<Canvas>();
                Camera camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
                if (RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screen, camera, out Vector2 local))
                {
                    float heightInFrame = (local.y - parent.rect.yMin) / parent.rect.height;
                    rect.anchorMin = rect.anchorMax = new Vector2(GameLobbyLayout.HintLeft, Mathf.Clamp(heightInFrame, .57f, .625f));
                    rect.anchoredPosition = Vector2.zero;
                }
            }
            _memorySpeech.alpha = 0f;
            _memorySpeechTween = DOTween.Sequence().SetUpdate(true).SetRecyclable(false)
                .Append(_memorySpeech.DOFade(1f, .24f)).AppendInterval(6.5f)
                .Append(_memorySpeech.DOFade(0f, .30f)).OnComplete(() =>
                {
                    _memorySpeechTween = null;
                    _memorySpeech.gameObject.SetActive(false);
                });
        }

        /// <summary>停止收藏脉冲，结束上一次操作留下的运行状态。</summary>
        private void StopMemoryPulse()
        {
            _memoryPulse?.Kill();
            _memoryPulse = null;
        }

        /// <summary>隐藏收藏对话气泡。</summary>
        private void HideMemorySpeech()
        {
            _memorySpeechTween?.Kill();
            _memorySpeechTween = null;
            if (_memorySpeech != null)
            {
                _memorySpeech.gameObject.SetActive(false);
            }
        }
    }
}
