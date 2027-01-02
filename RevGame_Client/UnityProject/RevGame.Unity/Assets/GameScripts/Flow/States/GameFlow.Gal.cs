using System;
using RevGame.Core;
using RevGame.UI;
using Revolution;
using Revolution.Gal;
using UnityEngine;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System.Collections.Generic;
#endif

namespace RevGame.Flow
{
    /// <summary>本部分集中实现游戏流程中的互动剧情相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class GameFlow
    {
        /// <summary>独立剧情场景只留相机与监听器；剧情面板在场景交割后由 Gal 域装配。</summary>
        public const string GalSceneName = "GalScene";
        /// <summary>小屋入口只读取独立讲稿。旧路径保留给已登记的预览命令，不再加载旧续篇。</summary>
        internal const string CottageStoryPath = CottageReader.ContentRoot + "/Book";
        /// <summary>独立场景下的小屋阅读会话，随切场或取消请求一起关闭。</summary>
        private CottageReader _cottage;
        /// <summary>请求贯穿切场景与首屏交付。取消后先还清资源，再返回大厅并解开过场锁。</summary>
        private RevCancellationTokenSource _galOpening;
        /// <summary>面板持有会话。流程只记归属，玩家自行关闭后剧情快照可立即回收。</summary>
        private WeakReference<RevGalSession> _galSession;

        /// <summary>加载、阅读和普通 Gal 面板共用独立场景门禁，直到实际退出。</summary>
        public bool IsGalPlaying => _galOpening != null || _cottage != null || GetOwnedGalPanel() != null;

        /// <summary>判断当前条件是否允许打开互动剧情。</summary>
        private bool CanOpenGal => !_disposed && (Screen == GameScreen.Home || Screen == GameScreen.LevelSelect)
            && !IsTutorialActive && !IsGameplayBlocked && !RevUI.IsOpen<RevGalPanel>();

        /// <summary>从大厅或选关页进入独立场景。小屋读本与其他 Gal 剧情共用切场、取消和错误恢复，首屏揭幕后才算成功。</summary>
        public async RevTask<bool> OpenGalAsync(string storyPath, RevGalOptions options = null, string slot = null)
        {
            if (!CanOpenGal)
            {
                LastError = "请在大厅或选关空闲时打开 Gal 剧情";
                return false;
            }
            // 小屋独立下载必须在切场和预读剧情之前完成。
            bool cottage = storyPath == CottageStoryPath || storyPath == "Gal/Stories/yaya_days_together";
            if (cottage && (!await RevGame.UI.GameDownloads.RequireAsync("Cottage") || !CanOpenGal))
            {
                LastError = "小屋剧情尚未准备好";
                return false;
            }
            var request = new RevCancellationTokenSource();
            _galOpening = request;
            IsTransitioning = true;
            LastError = string.Empty;
            try
            {
                _loading = await RevUI.OpenAsync<LoadingPanel>();
                ThrowIfDisposed();
                RevScope.Detach(_loading);
                _loading.ResetCover();
                Report(0.02f, "正在翻开故事…");
                await RevTask.Yield();
                ThrowIfDisposed();
                request.Token.ThrowIfCancelled();
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                CheckDevelopmentFailure("before-scene");
#endif
                // 只在遮挡下转换相机。旧音频和宿主退出后才能创建新读本，取消沿用本轮的令牌。
                await SwitchMenuStageAsync(GalSceneName, p => Report(0.1f + 0.55f * p, "正在前往故事场景…"), request.Token);
                ThrowIfDisposed();
                if (RevScene.CurrentName != GalSceneName || RevScene.State != RevSceneLoadState.Done)
                {
                    throw new InvalidOperationException("未能进入剧情场景");
                }
                _activePresentation = null;
                Change(GameScreen.Gal);
                request.Token.ThrowIfCancelled();
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                CheckDevelopmentFailure("after-scene");
#endif
                Report(0.72f, "正在准备剧情画面…");
                GalStoryPlayback playback = null;
                if (cottage)
                {
                    // 下载门禁和场景交割都已完成。先登记所有者再等首屏，途中取消也能回收已借的图集。
                    _cottage = CottageReader.Create(_loading.transform.parent, this, options?.UseDefaultStorage == false);
                    await _cottage.PrepareAsync(request.Token);
                    ThrowIfDisposed();
                    request.Token.ThrowIfCancelled();
                }
                else
                {
                    var panel = await RevGal.OpenAsync(storyPath, options, slot, request.Token);
                    _galSession = new WeakReference<RevGalSession>(panel.Data);
                    // 迟到的退出通知不得关闭其他故事。
                    playback = GalStoryPlayback.Attach(panel, () =>
                    {
                        if (GetOwnedGalPanel() == panel)
                        {
                            ReturnHome();
                        }
                    }, null);
                    float deadline = Time.realtimeSinceStartup + 20f;
                    while (!playback.StageReady)
                    {
                        ThrowIfDisposed();
                        request.Token.ThrowIfCancelled();
                        if (GetOwnedGalPanel() != panel || Time.realtimeSinceStartup >= deadline)
                        {
                            throw new InvalidOperationException("剧情首屏画面没有完成加载");
                        }
                        await RevTask.Yield();
                    }
                }
                Report(1f, "故事已就绪");
                await _loading.FadeOutAsync();
                ThrowIfDisposed();
                request.Token.ThrowIfCancelled();
                RevUI.Close<LoadingPanel>();
                _loading = null;
                playback?.BeginVisiblePlayback();
                LastError = string.Empty;
                return true;
            }
            catch (Exception error) when ((error is RevOperationCanceledException || error is OperationCanceledException)
                && (_disposed || request.Token.IsCancelled))
            {
                CloseOwnedGalPanel();
                if (!_disposed)
                {
                    if (RevScene.CurrentName == GalSceneName)
                    {
                        await SwitchSceneAsync(GameScreen.Home);
                    }
                    else
                    {
                        RevUI.Close<LoadingPanel>();
                        _loading = null;
                    }
                }
                return false;
            }
            catch (Exception error)
            {
                CloseOwnedGalPanel();
                if (!_disposed)
                {
                    LastError = "剧情打开失败：" + error.Message;
                    RevLog.Exception(error, "剧情打开失败", "RevGame");
                    if (_loading != null)
                    {
                        _loading.SetData(new LoadingPanel.ProgressData(LoadProgress, LoadStep, LastError));
                    }
                }
                return false;
            }
            finally
            {
                if (ReferenceEquals(_galOpening, request))
                {
                    _galOpening = null;
                }
                IsTransitioning = false;
            }
        }

        /// <summary>取消未交付的请求；交付后沿用返回大厅流程，卸载 GalScene 并重新装配大厅。</summary>
        public bool CloseGal()
        {
            if (_disposed)
            {
                return false;
            }
            if (_galOpening != null)
            {
                _galOpening.Cancel();
                return true;
            }
            return Screen == GameScreen.Gal && !IsTransitioning && ReturnHome();
        }

        /// <summary>只关闭本流程拥有的会话。先摘掉小屋引用，回收期间无法再发出翻页请求。</summary>
        private void CloseOwnedGalPanel()
        {
            var reader = _cottage;
            _cottage = null;
            if (reader != null)
            {
                reader.Close();
                UnityEngine.Object.Destroy(reader.gameObject);
            }
            var panel = GetOwnedGalPanel();
            _galSession = null;
            if (panel != null)
            {
                RevUI.Close(panel);
            }
        }

        /// <summary>读取当前实例持有的互动剧情面板。</summary>
        private RevGalPanel GetOwnedGalPanel()
        {
            if (_galSession == null || !_galSession.TryGetTarget(out var session) || session.IsDisposed)
            {
                return null;
            }
            var panel = RevUI.Get<RevGalPanel>();
            return panel != null && ReferenceEquals(panel.Data, session) ? panel : null;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>每次预览独占内存档案，支持本次快存快读，关闭后和玩家档案互不影响。</summary>
        internal static RevGalOptions CreateGalPreviewOptions(bool animate)
        {
            var options = new RevGalOptions { UseDefaultStorage = false, Storage = new GalPreviewStorage() };
            if (!animate)
            {
                options.CharactersPerSecond = 0f;
            }
            return options;
        }

        /// <summary>与玩家共用独立场景流程，返回值表示接单，首屏需另查状态。</summary>
        internal bool TryOpenGalForTest(string path, bool animate)
        {
            if (!CanOpenGal || !RevGalValidation.IsLogicalPath(path))
            {
                return false;
            }
            OpenGalAsync(path, CreateGalPreviewOptions(animate)).Forget();
            return true;
        }

        /// <summary>阅读、答题与退出都复用正式按钮分派，测试入口不改写玩家的讲稿或旧存档。</summary>
        internal bool TryCottageAction(string action, string node)
        {
            return !IsTransitioning && _cottage != null && _cottage.TryActionForTest(action, node);
        }

        /// <summary>讲号和页码从一开始，越界或未准备完成时保持原位置。</summary>
        internal bool TryCottagePage(int lesson, int page)
        {
            return !IsTransitioning && _cottage != null && _cottage.TryPageForTest(lesson, page);
        }

        /// <summary>推进当前对白，支持核对节点 ID，防止迟到的测试请求推进下一句。</summary>
        internal bool TryAdvanceGalForTest(string expectedNode)
        {
            if (_cottage != null)
            {
                return TryCottageAction("next", expectedNode);
            }
            var playback = GetOwnedGalPanel()?.GetComponentInChildren<GalStoryPlayback>(true);
            return !IsTransitioning && playback != null && playback.AdvanceForTest(expectedNode);
        }

        /// <summary>自动化走正式流程入口，关闭默认存储以免污染玩家剧情档案。</summary>
        private void RegisterGalAutomation()
        {
            const string empty = "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("game.gal.open", "从 RevGame 流程请求打开 Gal 剧情",
                "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"},\"animate\":{\"type\":\"boolean\"}},\"required\":[\"path\"],\"additionalProperties\":false}",
                json =>
                {
                    var args = JsonUtility.FromJson<GalOpenArgs>(json);
                    bool accepted = TryOpenGalForTest(args.path, args.animate);
                    var state = GalAutomationState();
                    state["accepted"] = accepted;
                    return state;
                }, owner: this);
            RevRuntimeAutomation.Register("game.gal.state", "只读 Gal 场景、节点、实际字幕和已落屏的舞台素材", empty,
                _ => GalAutomationState(), readOnly: true, owner: this);
            RevRuntimeAutomation.Register("game.gal.close", "关闭 RevGame 管理的 Gal 剧情", empty,
                _ => new Dictionary<string, object> { ["closed"] = CloseGal() }, owner: this);
        }

        /// <summary>统一返回场景及过场状态。小屋另用真正显示的讲号、页号和互动选择填充当前页。</summary>
        internal Dictionary<string, object> GalAutomationState()
        {
            var panel = GetOwnedGalPanel();
            var playback = panel == null ? null : panel.GetComponentInChildren<GalStoryPlayback>(true);
            var frame = panel?.Data?.Frame;
            var state = new Dictionary<string, object>
            {
                ["screen"] = Screen.ToString(),
                ["scene"] = RevScene.CurrentName,
                ["transitioning"] = IsTransitioning,
                ["pending"] = _galOpening != null,
                ["playing"] = IsGalPlaying,
                ["blocked"] = IsGameplayBlocked,
                ["galDomain"] = RevScope.IsActive(GameDomain.Gal),
                ["lobbyDomain"] = RevScope.IsActive(GameDomain.Lobby),
                ["stageReady"] = playback != null && playback.StageReady,
                ["frameReady"] = !IsTransitioning && playback != null && playback.FrameReadyForTest,
                ["subtitleSoundStarted"] = playback != null && playback.SubtitleSoundStarted,
                ["nodeId"] = frame?.Id,
                ["nodeKind"] = frame?.Kind.ToString(),
                ["nodeToken"] = frame?.Token,
                ["visibleDialogue"] = panel?.VisibleDialogue,
                ["visibleSpeaker"] = playback?.VisibleSpeakerForTest,
                ["textComplete"] = panel != null && panel.TextComplete,
                ["backgroundSprite"] = playback?.BackgroundSpriteForTest,
                ["leftSprite"] = playback?.LeftSpriteForTest,
                ["centerSprite"] = playback?.CenterSpriteForTest,
                ["rightSprite"] = playback?.RightSpriteForTest,
                ["settingsOpen"] = panel != null && panel.SettingsOpen,
                ["historyOpen"] = panel != null && panel.HistoryOpen,
                ["error"] = LastError
            };
            if (_cottage != null)
            {
                _cottage.DescribeForTest(state);
            }
            return state;
        }

        /// <summary>集中保存互动剧情打开参数所需的数据，供场景流程在入口或结果中传递。</summary>
        [Serializable]
        private sealed class GalOpenArgs
        {
            /// <summary>保存路径，供场景流程读取。</summary>
            public string path;
            /// <summary>跟踪场景流程的动画播放是否成立。</summary>
            public bool animate;
        }

        /// <summary>集中处理互动剧情预览存储，供场景流程调用。</summary>
        private sealed class GalPreviewStorage : IRevGalStorage
        {
            /// <summary>保存槽位的键值映射，供场景流程按键重复查询。</summary>
            private readonly Dictionary<(string Story, string Slot), RevGalSave> _slots = new Dictionary<(string, string), RevGalSave>();
            /// <summary>保存进度的键值映射，供场景流程按键重复查询。</summary>
            private readonly Dictionary<string, RevGalProgress> _progress = new Dictionary<string, RevGalProgress>();

            /// <summary>读取槽位，并通过输出参数带回本次判断所需的结果。</summary>
            public RevGalSave ReadSlot(string story, string slot)
            {
                return _slots.TryGetValue((story, slot), out var save) ? save : null;
            }

            /// <summary>写入槽位。</summary>
            public void WriteSlot(string story, string slot, RevGalSave save)
            {
                _slots[(story, slot)] = save;
            }

            /// <summary>读取进度，并通过输出参数带回本次判断所需的结果。</summary>
            public RevGalProgress ReadProgress(string story)
            {
                return _progress.TryGetValue(story, out var progress) ? progress : null;
            }

            /// <summary>写入进度。</summary>
            public void WriteProgress(string story, RevGalProgress progress)
            {
                _progress[story] = progress;
            }
        }
#endif
    }
}
