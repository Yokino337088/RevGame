using RevGame.Patches;
using System;
using RevGame.Core;
using RevGame.Data;
using RevGame.Services;
using RevGame.UI;
using RevGame.View;
using Revolution;

namespace RevGame.Flow
{
    /// <summary>唯一流程控制者的剧情部分。播放立即锁住底层操作，收尾才恢复；不是第二台场景状态机。</summary>
    public sealed partial class GameFlow
    {
        /// <summary>全局流程自己的资源引用；只在重试或Dispose释放，不随章节重复加载。</summary>
        private RevResHandle _storyHandle;
        /// <summary>保存剧情书，供场景流程读取。</summary>
        private StoryBook _storyBook;
        /// <summary>仅当前篇章使用的立绘随面板存活。</summary>
        private GamePortraitScope _storyPortraits;
        /// <summary>当前播放篇章及从0开始的行号；未播放时篇章为空。</summary>
        private StoryBook.Episode _episode;
        /// <summary>保存剧情行，供场景流程读取。</summary>
        private int _storyLine;
        /// <summary>标记开发点播，决定能否触发首次教学和是否展示正式失败提示。</summary>
        private bool _storyPreview;
        /// <summary>章节在交接前播放时，面板可在当前页面独立取得目标章原画。</summary>
        private bool _storyIndependentBackdrop;
        /// <summary>每次播放/取消递增。异步加载回调带旧版本时不得再显示旧故事。</summary>
        private int _storyVersion;
        /// <summary>Busy从等待加载起就阻塞底层；Visible只在UI实际打开后允许翻页。</summary>
        private bool _storyBusy;
        /// <summary>跟踪场景流程的剧情可见是否成立。</summary>
        private bool _storyVisible;
        /// <summary>玩家读到末句或主动跳过时执行一次。取消播放只丢弃回调。</summary>
        private Action _storyCompleted;
        /// <summary>首次第一章的实操引导开关；始终在正式Battle域和GameScene内。</summary>
        public bool IsTutorialActive
        {
            get; private set;
        }
        /// <summary>重播不写首次教学完成标记；返回大厅或正常收尾清除。</summary>
        private bool _tutorialReplay;
        /// <summary>标记是否剧情播放中。</summary>
        public bool IsStoryPlaying
        {
            get
            {
                return _storyBusy;
            }
        }
        /// <summary>提供场景流程中剧情标识的当前值。</summary>
        public string StoryId
        {
            get
            {
                return _episode == null ? string.Empty : _episode.Id;
            }
        }
        /// <summary>提供场景流程中剧情行的当前值。</summary>
        public int StoryLine
        {
            get
            {
                return _storyLine;
            }
        }
        /// <summary>提供场景流程中剧情内容的当前值。</summary>
        public StoryBook StoryContent
        {
            get
            {
                return _storyBook;
            }
        }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>立绘、面板与背景全部交付后才允许翻页。</summary>
        public bool IsStoryReady
        {
            get
            {
                return _storyVisible;
            }
        }
#endif

        /// <summary>应玩家回看或开发指令播放序章。复用剧情的操作门禁和翻页流程，完成后回到原界面，返回 true 表示已接受。</summary>
        public bool ReplayOpeningStory()
        {
            if (_disposed || IsGameplayBlocked || IsTutorialActive || _storyBook == null || Screen == GameScreen.Exit)
            {
                LastError = "请等待资源、过场、剧情或教学结束后再播放初始剧情";
                return false;
            }
            LastError = string.Empty;
            // 不传完成回调：读完回到当前界面，不能借重播把玩家存档标成已完成。
            PlayStory("opening", null);
            return true;
        }
        /// <summary>应玩家重玩或开发指令进入正式教学。重播替换当前战役并独立于首次教学存档，返回 true 表示已接受。</summary>
        public bool ReplayTutorial()
        {
            if (_disposed || IsGameplayBlocked || IsTutorialActive || Screen == GameScreen.Exit)
            {
                LastError = "请等待当前过场/剧情/教学结束，或先返回大厅再重播";
                return false;
            }
            LastError = string.Empty;
            _tutorialReplay = true;

            if (Screen == GameScreen.Home)
            {
                BeginTutorialIntroduction();
            }
            else
            {
                // 先通过唯一场景交接器退出旧战斗域，不能在Battle状态直接再开一份教学。
                IsTransitioning = true;
                ReplayTutorialFromHomeAsync();
            }
            return true;
        }
        /// <summary>跨场景重播时先回大厅，交接通过后再打开教学引子。</summary>
        private async void ReplayTutorialFromHomeAsync()
        {
            await SwitchSceneAsync(GameScreen.Home);

            if (_disposed || !string.IsNullOrEmpty(LastError))
            {
                _tutorialReplay = false;
                return;
            }
            BeginTutorialIntroduction();
        }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>开发态从当前界面预览任意对白。只展示内容，不交割场景、不执行首次剧情或章节完成回调。</summary>
        public bool PreviewStoryForTest(string id)
        {
            if (_disposed || _storyBook == null || Screen == GameScreen.Exit)
            {
                LastError = "剧情资源尚未就绪，请等待游戏启动完成";
                return false;
            }
            if (Screen != GameScreen.Home && Screen != GameScreen.LevelSelect && Screen != GameScreen.Battle)
            {
                LastError = "请在大厅、选关或远征中预览剧情";
                return false;
            }
            if (_storyBusy)
            {
                LastError = "已有剧情在播放，请读完或跳过后再预览";
                return false;
            }
            if (IsTutorialActive || IsGameplayBlocked)
            {
                LastError = "请先结束当前教学、过场或演出，或关闭设置后再预览";
                return false;
            }
            // 先查篇章，输入错误只拒绝GM，不启动异步资源加载。
            try
            {
                _storyBook.Find(id);
            }
            catch (InvalidOperationException error)
            {
                LastError = error.Message;
                return false;
            }
            LastError = string.Empty;
            PlayStory(id, null, preview: true);
            return true;
        }
#endif

        /// <summary>配置走Revolution资源句柄，全局流程持有且成对释放；不随战斗域卸载。</summary>
        private async RevTask LoadStoryAsync()
        {
            if (_storyHandle != null)
            {
                RevResManager.Release("Config/Story", "StoryBook", RevResLifetime.Manual);
                _storyHandle = null;
            }
            // 过场前后由 GameFlow 持有故事目录，沿用宿主决定的释放时机。
            _storyHandle = RevResManager.LoadAsync("Config/Story", "StoryBook", typeof(StoryBook), null, RevResGroup.Scene, lifetime: RevResLifetime.Manual);
            while (_storyHandle.IsLoading)
            {
                await RevTask.Yield();
                ThrowIfDisposed();
            }
            _storyBook = _storyHandle.Content as StoryBook;

            if (_storyBook == null)
            {
                throw new InvalidOperationException("剧情资产加载失败：" + _storyHandle.ErrorReason);
            }
            _storyBook.Validate();
            await RevServices.GetRequired<View.GameSpriteAtlasService>().PreloadAsync(new[] { "UIMenus" });
            RevSound.Preload("Place");
        }
        /// <summary>默认开放内容的会话直接留在大厅。手动重播使用同一套剧情，首次位图由实际完成提交。</summary>
        private void BeginIntroduction()
        {
            if (Consts.ContentOpenByDefault)
            {
                return;
            }

            var progress = RevServices.GetRequired<StoryProgress>();

            if (!progress.OpeningComplete)
            {
                PlayStory("opening", () => { progress.CompleteOpening(); BeginTutorialIntroduction(); });
            }
            else if (!progress.TutorialComplete)
            {
                BeginTutorialIntroduction();
            }
        }

        /// <summary>启动教学序章介绍。</summary>
        private void BeginTutorialIntroduction()
        {
            PlayStory("tutorial", StartTutorialPractice);
        }

        /// <summary>两种进场选择都走同一个教学棋盘和场景交接。</summary>
        private void StartTutorialPractice()
        {
            IsTutorialActive = true;
            _chapter = 1;
            IsTransitioning = true;
            SwitchFromButtonAsync(GameScreen.Battle);
        }
        /// <summary>同一次切章中可能仍在淡出显示领取对勾的奖励卡，持有该对象直至反馈完成。</summary>
        private RewardPanel _chapterRewardReceipt;

        /// <summary>提交奖励前登记反馈对象。转场和独立对白都等领取对勾退场后再展开。</summary>
        internal void ShowChapterRewardReceipt(RewardPanel panel)
        {
            _chapterRewardReceipt = panel;
        }

        /// <summary>奖励页完成退场后解除等待。旧实例关闭时不会影响新开的奖励页。</summary>
        internal void ClearChapterRewardReceipt(RewardPanel panel)
        {
            if (ReferenceEquals(_chapterRewardReceipt, panel))
            {
                _chapterRewardReceipt = null;
            }
        }

        /// <summary>选关、读档和领奖共用首回合对白资格。转场前先确定是否要把操作权交给剧情。</summary>
        private bool ShouldPlayCampaignChapterStory(int chapter, int round)
        {
            var progress = RevServices.GetRequired<StoryProgress>();
            return !Consts.IsTestPlayer && !IsTutorialActive &&
                // 测试包、教学、回合和玩家重播偏好先由宿主判定，规则只能在允许时决定本次是否展示。
                progress.ShouldPlayCampaignChapter(chapter, round, RevServices.GetRequired<YayaMemoryProgress>().Cleared) &&
                GameRulesPatch.ChapterIntro(chapter, round, progress.ReplayCampaignChapters);
        }

        /// <summary>在目标场地交付前独立播放章前对白。只有读完或跳过后才执行进场回调。</summary>
        private bool PlayCampaignChapterStory(int chapter, int round, Action completed)
        {
            if (!ShouldPlayCampaignChapterStory(chapter, round))
            {
                return false;
            }
            PlayStory("chapter" + chapter, completed, independentBackdrop: true);
            return true;
        }
        /// <summary>等待当前过场和奖励反馈，然后打开对白。章前对白与开发预览可以独立加载原画。</summary>
        private async void PlayStory(string id, Action completed, bool preview = false, bool independentBackdrop = false)
        {
            int version = ++_storyVersion;
            _storyBusy = true;
            _storyVisible = false;
            _storyLine = 0;
            _storyCompleted = completed;
            _storyPreview = preview;
            _storyIndependentBackdrop = preview || independentBackdrop;
            try
            {
                _episode = _storyBook.Find(id);
                int backgroundChapter = _episode.BackgroundChapter;
                while (!_disposed && version == _storyVersion && (IsTransitioning || _loading != null ||
                    (_chapterRewardReceipt != null && _chapterRewardReceipt.ShowingReceipt) ||
                    (!_storyIndependentBackdrop && Screen == GameScreen.Battle && _activePresentation != null && !_activePresentation.IsChapterBackgroundReady)))
                {
                    if (backgroundChapter > 0 && !string.IsNullOrEmpty(_activePresentation?.BackgroundLoadError))
                    {
                        // 背景失败由场景交接流程显示返回入口。结束本次等待，避免剧情继续锁输入或另开一份错误面板。
                        CancelStory();
                        return;
                    }
                    await RevTask.Yield();
                }
                if (_disposed || version != _storyVersion)
                {
                    return;
                }
                _chapterRewardReceipt = null;
                if (!_storyIndependentBackdrop && backgroundChapter > 0 &&
                    (Screen != GameScreen.Battle || _activePresentation == null || _activePresentation.BackgroundChapter != backgroundChapter))
                {
                    throw new InvalidOperationException("剧情背景与当前章节未交付：" + backgroundChapter);
                }
                using var storyPrefab = FrontPanelWarmup.BeginPrefab<StoryPanel>();
                var portraits = new GamePortraitScope();
                _storyPortraits = portraits;
                double slice = UnityEngine.Time.realtimeSinceStartupAsDouble;
                bool hasLegacy = false;
                foreach (var line in _episode.Lines)
                {
                    var portrait = _storyBook.ResolvePortraitReference(_episode, line, out _);
                    if (portrait.Reference.IsSet)
                    {
                        await portraits.WarmAsync(portrait.Reference);
                    }
                    else
                    {
                        hasLegacy = true;
                    }
                    // 图集命中时单句也可能同步创建新切片，成批准备仍给过场和输入让帧。
                    if (UnityEngine.Time.realtimeSinceStartupAsDouble - slice >= .0015)
                    {
                        await RevTask.Yield();
                        slice = UnityEngine.Time.realtimeSinceStartupAsDouble;
                    }
                    if (_disposed || version != _storyVersion)
                    {
                        return;
                    }
                }
                if (hasLegacy)
                {
                    foreach (string atlas in _episode.PortraitAtlasNames ?? Array.Empty<string>())
                    {
                        await portraits.WarmAtlasAsync(atlas);
                    }
                }
                if (_disposed || version != _storyVersion)
                {
                    return;
                }
                var panel = await FrontPanelWarmup.OpenAsync<StoryPanel>(
                    RevUI.OpenTracked<StoryPanel, StoryPanel.Frame>(StoryFrame(), deferAssembly: true));

                if (_disposed || version != _storyVersion)
                {
                    // 只关闭本次迟到的面板；若缓存实例已被新剧情接管，不能误关它。
                    if (panel != null && panel.Data != null && panel.Data.Version == version)
                    {
                        RevUI.Close(panel);
                    }
                    return;
                }
                if (panel == null)
                {
                    throw new InvalidOperationException("剧情面板加载失败");
                }
                await panel.PrepareBackdropAsync();
                if (_disposed || version != _storyVersion)
                {
                    return;
                }
                _storyVisible = true;
            }
            catch (Exception error)
            {
                if (_disposed || version != _storyVersion)
                {
                    return;
                }
                CancelStory();
                LastError = error.Message;
                if (preview)
                {
                    RevLog.Exception(error, "剧情预览加载失败，已解除预览门禁", "RevGame");
                    return;
                }
                RevLog.Exception(error, "剧情未完成，保留首次进度以便下次重试", "RevGame");
                ShowStoryFailureAsync(error.Message);
            }
        }
        /// <summary>剧情或后续切章失败时打开带返回入口的错误提示，玩家可回大厅再选关。</summary>
        private async void ShowStoryFailureAsync(string reason, string title = "剧情加载失败")
        {
            if (_disposed || IsTransitioning || _loading != null)
            {
                return;
            }
            int story = _storyVersion;
            int request = ++_failureRequest;
            GameScreen original = Screen;
            try
            {
                RevUIOpenTicket ticket = RevUI.OpenTracked<LoadingPanel>();
                RevUIOpenStatus status = await ticket.WaitAsync();
                if (_disposed || request != _failureRequest || IsTransitioning || _loading != null || status == RevUIOpenStatus.Cancelled)
                {
                    return;
                }
                // 仅在没有后续遮挡接管时撤掉本请求交付的过期面板。
                if (story != _storyVersion || Screen != original)
                {
                    if (status == RevUIOpenStatus.Succeeded)
                    {
                        RevUI.Close<LoadingPanel>();
                    }
                    return;
                }
                LoadingPanel panel = RevUI.Get<LoadingPanel>();
                if (status != RevUIOpenStatus.Succeeded || panel == null || !panel.IsOpened)
                {
                    RevLog.Error("错误提示未能交付：" + ticket.Reason, "RevGame");
                    return;
                }
                _loading = panel;
                RevScope.Detach(panel);
                panel.ResetCover();
                LastError = reason;
                panel.SetData(new LoadingPanel.ProgressData(0f, title, reason));
            }
            catch (Exception error)
            {
                if (!_disposed && request == _failureRequest && !IsTransitioning)
                {
                    RevLog.Exception(error, "剧情错误提示打开失败", "RevGame");
                }
            }
        }
        /// <summary>把当前语句、表情及可用的原画加载方式交给面板。</summary>
        private StoryPanel.Frame StoryFrame()
        {
            var portrait = _storyBook.ResolvePortraitReference(_episode, _episode.Lines[_storyLine], out int index);
            return new StoryPanel.Frame
            {
                Book = _storyBook, Episode = _episode, Index = _storyLine, Version = _storyVersion,
                AllowIndependentBackdrop = _storyIndependentBackdrop,
                Portrait = portrait.Reference.IsSet ? _storyPortraits.Get(portrait.Reference) : portrait.Legacy,
                ExpressionIndex = index
            };
        }
        /// <summary>推进到下一句。普通点击由 StoryView 确认本句完整后转发，末句关闭并执行一次完成回调。</summary>
        public bool AdvanceStory()
        {
            if (!_storyVisible || _episode == null || _disposed)
            {
                return false;
            }
            if (++_storyLine < _episode.Lines.Length)
            {
                RevUI.Get<StoryPanel>().SetData(StoryFrame());
                return true;
            }
            Action completed = _storyCompleted;
            CancelStory();
            completed?.Invoke();
            return true;
        }
        /// <summary>仅首次自动开场提供直达棋盘实操的选项，回看片段仍按当前篇章收尾。</summary>
        internal bool CanSkipOpeningToPractice => _storyVisible && !_storyPreview && _episode?.Id == "opening" &&
            _storyCompleted != null && !RevServices.GetRequired<StoryProgress>().OpeningComplete;

        /// <summary>结束当前对白。首次开场可从确认框直达棋盘，其他情况交给篇章自己的完成回调。</summary>
        public bool SkipStory(bool startPractice = false)
        {
            if (!_storyVisible || _episode == null || _disposed)
            {
                return false;
            }
            if (startPractice && CanSkipOpeningToPractice)
            {
                CancelStory();
                RevServices.GetRequired<StoryProgress>().CompleteOpening();
                StartTutorialPractice();
                return true;
            }
            Action completed = _storyCompleted;
            CancelStory();
            completed?.Invoke();
            return true;
        }
        /// <summary>使未完成的加载和回调失效，关闭面板并归还立绘，取消时保留当前战役状态。</summary>
        private void CancelStory()
        {
            ++_storyVersion;
            _storyVisible = false;
            _storyBusy = false;
            _storyIndependentBackdrop = false;
            _storyCompleted = null;
            _episode = null;
            _chapterRewardReceipt = null;
            RevUI.Close<StoryPanel>();
            // 转场交给对白的手牌和信息栏在读完、跳过、离场或加载失败时统一归还。
            if (_chapterStoryPanels != null)
            {
                RestorePassagePanels(_chapterStoryPanels);
                _chapterStoryPanels = null;
            }
            _storyPortraits?.Dispose();
            _storyPortraits = null;
        }
        /// <summary>教学实操完成后启动第一场战斗并播放第一章对白。教学进度由本次是否为教学重播决定。</summary>
        public bool CompleteTutorial()
        {
            var lesson = RevLogic.Get<TutorialLogic>();

            if (IsGameplayBlocked || !IsTutorialActive || Screen != GameScreen.Battle || lesson == null ||
                lesson.Step != TutorialStep.Ready || !lesson.CanAutoStart)
            {
                return false;
            }
            // 先走正常开战验证，确认本局确实进入战斗后再提交教学完成状态。
            if (!RevServices.GetRequired<IBattleService>().StartBattle())
            {
                return false;
            }
            if (!_tutorialReplay)
            {
                RevServices.GetRequired<StoryProgress>().CompleteTutorial();
                StartTutorialCampaignCheckpoint();
            }
            _tutorialReplay = false;
            IsTutorialActive = false;
            RevUI.Close<TutorialPanel>();
            PlayStory("chapter1", null);
            return true;
        }
    }
}
