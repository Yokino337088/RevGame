using System;
using RevGame.Core;
using RevGame.Services;
using RevGame.UI;
using RevGame.View;
using Revolution;
using UnityEngine;

namespace RevGame.Flow
{
    /// <summary>远征在同一战斗域内换章。流程负责发奖、等待新场地和锁定操作，绘制由相机负责。</summary>
    public sealed partial class GameFlow
    {
        /// <summary>一次领奖拥有的过场状态。对象身份同时用于判断异步等待期间是否已经离场。</summary>
        private sealed class PassageSession
        {
            /// <summary>临时借用的纸片材质模板。结束时先撤相机命令再归还。</summary>
            internal RevResLease Template;
            /// <summary>保留旧章实时动效并在新战场上绘制的实例，只属于本次领奖。</summary>
            internal ChapterPassage Drawing;
            /// <summary>原战斗信息栏。过场期间暂时淡出，收尾恢复原透明度。</summary>
            internal CanvasGroup Hud;
            /// <summary>进入过场前信息栏的实际透明度。</summary>
            internal float HudAlpha;
            /// <summary>第一回合的手牌与操作面板，异步打开后才有值。</summary>
            internal CanvasGroup Prepare;
            /// <summary>本次领奖将要进入的章节，从 2 到 6。</summary>
            internal int Destination;
            /// <summary>领奖时确定的首回合对白资格。为真时手牌和信息栏保持隐藏，直到对白退出。</summary>
            internal bool StoryAfterPassage;
            /// <summary>只在新场地完成装配后推进，范围为零到一。</summary>
            internal float Progress;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            /// <summary>开发态暂借目标章画面。清理时撤销颜色与格面，无须经过发奖逻辑。</summary>
            internal GamePresentation.ChapterPassagePreview Preview;
#endif
        }

        /// <summary>从接受奖励到尾部星光消失始终持有。清空后旧回调不能再发奖或修改面板。</summary>
        private PassageSession _passage;

        /// <summary>转场绘制已释放，仍由章前对白暂时隐藏的备战界面。关闭对白时归还。</summary>
        private PassageSession _chapterStoryPanels;

        /// <summary>供准备面板、输入和固定步共同查询。场地异步装配也计入这段时间。</summary>
        public bool IsChapterPassageActive => _passage != null;

        /// <summary>新背景被接管时，由场地把上一章的资源所有权移给正在绘制的过场。</summary>
        internal ChapterPassage ActiveChapterPassage => _passage?.Drawing;

        /// <summary>按下一章的通关记录决定是否接管本次领奖。返回 false 时由调用方继续独立对白或直接发奖。</summary>
        private bool TryStartChapterPassage(IBattleService battle, int destination, int index)
        {
            var progress = RevServices.GetRequired<StoryProgress>();
            if (_activePresentation == null ||
                !progress.ShouldPlayCampaignPassage(destination, RevServices.GetRequired<YayaMemoryProgress>().Cleared))
            {
                return false;
            }
            var session = new PassageSession
            {
                Destination = destination,
                StoryAfterPassage = ShouldPlayCampaignChapterStory(destination, 1)
            };
            _passage = session;
            PlayChapterPassageAsync(session, battle, index).Forget();
            return true;
        }

        /// <summary>领取对勾淡出时借材质并收起信息栏。模板缺失只省略特效，奖励仍由唯一业务入口提交。</summary>
        private async RevTask PreparePassageAsync(PassageSession session)
        {
            session.Template = RevResManager.LoadOwnedAsync("Material/Board", "ChapterPassage", typeof(Material),
                nameof(ChapterPassage), group: RevResGroup.Scene);
            var hud = RevUI.Get<BattleHudPanel>();
            if (hud != null)
            {
                session.Hud = hud.GetComponent<CanvasGroup>() ?? hud.gameObject.AddComponent<CanvasGroup>();
                session.HudAlpha = session.Hud.alpha;
            }
            RevUI.Close<RewardPanel>();
            float start = Time.realtimeSinceStartup;
            while (_passage == session)
            {
                float elapsed = Time.realtimeSinceStartup - start;
                if (session.Hud != null)
                {
                    session.Hud.alpha = session.HudAlpha * (1 - Mathf.SmoothStep(0, 1, elapsed / .18f));
                }
                if (elapsed >= .18f && !session.Template.Handle.IsLoading &&
                    (_chapterRewardReceipt == null || !_chapterRewardReceipt.ShowingReceipt))
                {
                    break;
                }
                if (elapsed > 4f)
                {
                    throw new TimeoutException("章间材质或领奖反馈等待超时");
                }
                await RevTaskScheduler.NextFrame();
            }
            if (_passage == session && _activePresentation != null)
            {
                session.Drawing = _activePresentation.CaptureChapterPassage(session.Template.Handle.Content as Material,
                    session.Destination - 1, session.Destination);
            }
        }

        /// <summary>捕获旧画后只发一次奖励。等新章背景、棋盘和手牌就绪再揭幕，揭幕完成后才交给首回合剧情。</summary>
        private async RevTask PlayChapterPassageAsync(PassageSession session, IBattleService battle, int index)
        {
            try
            {
                try
                {
                    await PreparePassageAsync(session);
                }
                catch (Exception error)
                {
                    if (_passage == session)
                    {
                        RevLog.Warn("章间纸片未能装配，沿正常流程进入下一章：" + error.Message, "RevGame");
                    }
                }

                // 退出、换域和开发直达都先撤销本次接单。不能让迟到的素材回调再提交一次选择。
                if (_passage != session || _disposed || Screen != GameScreen.Battle ||
                    battle.Chapter + 1 != session.Destination || battle.Phase != GamePhase.Reward)
                {
                    return;
                }
                if (!battle.ChooseReward(index))
                {
                    ShowStoryFailureAsync(battle.LastError, "远征切章失败");
                    return;
                }
                // 即便设备无法绘制纸片，也要等新场地就绪后再开对白，避免漏播或借到上章的原画。
                float deadline = Time.realtimeSinceStartup + 30f;
                while (_passage == session && _activePresentation != null)
                {
                    // 旧画完整覆盖新场地的加载过程。原画和棋格的错误由各自原有入口显示。
                    if (_activePresentation.ChapterArtFailed)
                    {
                        return;
                    }
                    if (_activePresentation.CanRevealChapter(session.Destination) && RevUI.IsOpen<PreparePanel>())
                    {
                        session.Prepare = RevUI.Get<PreparePanel>().GetComponent<CanvasGroup>();
                        break;
                    }
                    if (Time.realtimeSinceStartup > deadline)
                    {
                        ShowChapterBackgroundFailure("等待下一章棋盘或手牌超时");
                        return;
                    }
                    await RevTaskScheduler.NextFrame();
                }

                if (_passage != session || _activePresentation == null)
                {
                    return;
                }
                if (session.Drawing?.Available == true)
                {
                    await AnimateChapterPassageAsync(session, ChapterPassage.Duration);
                    if (session.StoryAfterPassage && _passage == session)
                    {
                        // 让相机先画出揭幕的最后一帧。剧情一启动，相机便会隐藏棋盘和棋子。
                        await RevTaskScheduler.NextFrame();
                    }
                }
                // 中途回大厅或开发直达会撤销会话。只有同一次领奖交付的目标章才能接管对白。
                if (session.StoryAfterPassage && _passage == session && !_disposed && !IsTransitioning &&
                    Screen == GameScreen.Battle && battle.Chapter == session.Destination &&
                    battle.Round == 1 && battle.Phase == GamePhase.Prepare)
                {
                    // 同一帧撤下纸片并由剧情锁住输入。此时已经领奖，读完或跳过均无须再次提交。
                    CancelChapterPassage(openingStory: true);
                    PlayStory("chapter" + session.Destination, null);
                }
            }
            finally
            {
                if (_passage == session)
                {
                    CancelChapterPassage();
                }
            }
        }

        /// <summary>正式换章与开发预览共用播放时钟。取消后不会再触碰相机或手牌。</summary>
        private async RevTask AnimateChapterPassageAsync(PassageSession session, float duration)
        {
            // 每帧最多跨过 50 毫秒，首次着色器编译或窗口恢复时保留中间画面。
            while (_passage == session && session.Drawing.Available && session.Progress < 1)
            {
                await RevTaskScheduler.NextFrame();
                if (_passage != session)
                {
                    return;
                }
                session.Progress = Mathf.Min(1, session.Progress + Mathf.Min(.05f, Time.unscaledDeltaTime) / duration);
                session.Drawing.SetProgress(session.Progress);
                if (session.StoryAfterPassage)
                {
                    // 对白加载期间继续遮住操作区，避免准备界面在转场与对白之间闪现。
                    continue;
                }
                // 星尘收尾时才显出手牌，避免六张新牌和旧章同时出现。最后一帧才放行输入。
                float alpha = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.82f, 1, session.Progress));
                if (session.Hud != null)
                {
                    session.Hud.alpha = session.HudAlpha * alpha;
                }
                if (session.Prepare != null)
                {
                    session.Prepare.alpha = alpha;
                }
            }
        }

        /// <summary>使等待失效并释放临时绘制。若紧接章前对白，只把隐藏的界面留给对白收尾时恢复。</summary>
        private void CancelChapterPassage(bool openingStory = false)
        {
            var session = _passage;
            if (session == null)
            {
                return;
            }
            _passage = null;
            session.Drawing?.Dispose();
            session.Template?.Dispose();
            if (session.Drawing != null && !_disposed)
            {
                // 等 Unity 销毁旧网格与材质。切场或再次换章时由新流程负责闲置资源清理。
                FlushPassageResourcesAsync().Forget();
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            if (session.Preview != null)
            {
                session.Preview.Dispose();
                return;
            }
#endif
            if (openingStory)
            {
                session.Drawing = null;
                session.Template = null;
                _chapterStoryPanels = session;
                return;
            }
            RestorePassagePanels(session);
        }

        /// <summary>转场或接续对白结束后恢复原有透明度和手牌操作。离场时面板可能已经关闭。</summary>
        private void RestorePassagePanels(PassageSession session)
        {
            if (session.Hud != null)
            {
                session.Hud.alpha = session.HudAlpha;
            }
            if (RevUI.IsOpen<PreparePanel>())
            {
                SetPrepareHidden(false);
            }
        }

        /// <summary>转场结束后的下一帧归还零引用包。预览还原时，原场景仍持有的素材由引用计数保护。</summary>
        private async RevTask FlushPassageResourcesAsync()
        {
            await RevTaskScheduler.NextFrame();
            if (!_disposed && Screen == GameScreen.Battle && !IsTransitioning && _passage == null)
            {
                RevResManager.FlushUnused();
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>开发者在当前远征预览任一其它章节。目标零表示下一章，第六章时回看第一章。</summary>
        internal bool PlayChapterPassageForDevelopment(int destination, float duration)
        {
            if (_disposed || Screen != GameScreen.Battle || IsGameplayBlocked || IsTutorialActive || _activePresentation == null)
            {
                LastError = "请进入远征并等棋盘就绪，关闭设置或结束当前演出后再试";
                return false;
            }
            var battle = RevServices.GetRequired<IBattleService>();
            int source = battle.Chapter;
            if (destination == 0)
            {
                destination = source == Consts.ChapterCount ? 1 : source + 1;
            }
            if (destination < 1 || destination > Consts.ChapterCount || destination == source)
            {
                LastError = "目标章填 0 或 1～6，目标美术须与当前章不同";
                return false;
            }
            if (!(duration >= .5f && duration <= 10f) || !_activePresentation.CanRevealChapter(source))
            {
                LastError = "播放时间须为 0.5～10 秒，且当前章棋盘及棋子已就绪";
                return false;
            }
            LastError = string.Empty;
            var session = new PassageSession
            {
                Destination = destination,
                Preview = new GamePresentation.ChapterPassagePreview(_activePresentation, source, destination)
            };
            _passage = session;
            PreviewChapterPassageAsync(session, source, duration).Forget();
            return true;
        }

        /// <summary>中止本次调试播放并还原现有对局画面。正式领奖过场使用原业务生命周期。</summary>
        internal bool StopChapterPassagePreview()
        {
            if (_passage?.Preview == null)
            {
                return false;
            }
            CancelChapterPassage();
            return true;
        }

        /// <summary>以当前战斗相机走正式消散绘制。目标画面停留一秒，随后恢复本章。</summary>
        private async RevTask PreviewChapterPassageAsync(PassageSession session, int source, float duration)
        {
            try
            {
                session.Template = RevResManager.LoadOwnedAsync("Material/Board", "ChapterPassage", typeof(Material),
                    "ChapterPassagePreview", group: RevResGroup.Scene);
                await session.Preview.LoadAsync();
                if (_passage != session)
                {
                    return;
                }
                RevResHandle handle = session.Template.Handle;
                float deadline = Time.realtimeSinceStartup + 8f;
                while (_passage == session && handle.IsLoading && Time.realtimeSinceStartup < deadline)
                {
                    await RevTaskScheduler.NextFrame();
                }
                if (_passage != session)
                {
                    return;
                }
                session.Drawing = _activePresentation.CaptureChapterPassage(handle.Content as Material, source, session.Destination);
                session.Preview.Show();
                await AnimateChapterPassageAsync(session, duration);
                if (_passage == session && session.Progress >= 1)
                {
                    await RevTask.Delay(1000);
                }
            }
            catch (Exception error)
            {
                if (_passage == session)
                {
                    LastError = "章间转场预览失败：" + error.Message;
                    RevLog.Warn(LastError, "RevGame");
                }
            }
            finally
            {
                if (_passage == session)
                {
                    CancelChapterPassage();
                }
            }
        }

        /// <summary>只读转场和接续对白状态。GM 可在同一帧区分等待揭幕、正在消散和剧情接管。</summary>
        internal object ChapterPassageState()
        {
            return new System.Collections.Generic.Dictionary<string, object>
            {
                ["active"] = IsChapterPassageActive,
                ["target"] = _passage?.Destination ?? 0,
                ["drawing"] = _passage?.Drawing?.Available == true,
                ["sourceClockAdvanced"] = _passage?.Drawing?.SourceClockAdvanced == true,
                ["preview"] = _passage?.Preview != null,
                ["storyPending"] = _passage?.StoryAfterPassage == true,
                ["storyPlaying"] = IsStoryPlaying,
                ["episode"] = StoryId,
                ["error"] = LastError,
                ["revealing"] = _passage != null && _passage.Progress > 0 && _passage.Progress < 1,
                ["progress"] = _passage?.Progress ?? 0f,
                ["background"] = _activePresentation == null ? 0 : _activePresentation.BackgroundChapter,
                ["surface"] = _passage?.Preview?.DisplayedSurfaceChapter ??
                    (_activePresentation == null ? 0 : _activePresentation.BoardSurfaceChapter),
                ["blocked"] = IsGameplayBlocked,
                ["replay"] = RevServices.GetRequired<StoryProgress>().ReplayCampaignChapters
            };
        }
#endif
    }
}
