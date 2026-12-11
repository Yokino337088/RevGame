// RevActionSequence唯一编排：慢动作镜头→章节死亡→棋盘波浪→积分弹幕→章节收尾剧情。
// 蓝图一次Build，运行时状态属于一个GameFlow；finally恢复镜头/时间/视图，取消和失败也执行。
using System;
using DG.Tweening;
using RevGame.Core;
using RevGame.Services;
using RevGame.UI;
using RevGame.View;
using Revolution;
using UnityEngine;

namespace RevGame.Flow
{
    /// <summary>本部分集中实现游戏流程中的首领胜利相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class GameFlow
    {
        /// <summary>场景流程读取的首领胜利时序，由当前实例提供。</summary>
        private static readonly RevSequenceDefinition BossVictorySequence = RevSequence.Create("Boss击败章节演出", RevSequenceConcurrency.RejectPerSource)
            .WaitTask(ctx => ctx.SourceAs<GameFlow>().VictoryFocusAsync(), "慢动作主将特写", cancelOnFailure: true)
            .WaitTask(ctx => ctx.SourceAs<GameFlow>().VictoryDeathAsync(), "本章专属死亡", cancelOnFailure: true)
            .WaitTask(ctx => ctx.SourceAs<GameFlow>().VictoryWaveAsync(), "棋盘胜利波浪", cancelOnFailure: true)
            .WaitTask(ctx => ctx.SourceAs<GameFlow>().VictoryBannerAsync(), "击败与章节积分", cancelOnFailure: true)
            .WaitTask(ctx => ctx.SourceAs<GameFlow>().VictoryStoryAsync(), "章节收尾剧情", cancelOnFailure: true)
            .Finally(f => f.Do("恢复时间镜头与视图", ctx => ctx.SourceAs<GameFlow>().CleanupVictoryVisuals()))
            .OnCompleted(run => run.Context.SourceAs<GameFlow>().FinishVictory(true))
            .OnCancelled(run => run.Context.SourceAs<GameFlow>().FinishVictory(false))
            .Build();

        /// <summary>保存胜利执行器，供场景流程读取。</summary>
        private RevSequenceRunner _victoryRunner;
        /// <summary>保存胜利处理，供场景流程读取。</summary>
        private RevSequenceHandle _victoryHandle;
        /// <summary>保存胜利信息，供场景流程读取。</summary>
        private BossDefeatedInfo _victoryInfo;
        /// <summary>保存胜利棋盘，供场景流程读取。</summary>
        private BoardView _victoryBoard;
        /// <summary>保存胜利表现，供场景流程读取。</summary>
        private GamePresentation _victoryPresentation;
        /// <summary>保存胜利补间动画的动画引用，供场景流程停止或替换本次播放。</summary>
        private Tween _victoryTween;
        /// <summary>本次演出独有的声音句柄；取消只停止自己，不能停止其它业务音效。</summary>
        private RevSoundHandle _victorySound;
        /// <summary>本章解体重音的独立句柄，取消时不影响场景已登记的其它技能声音。</summary>
        private RevSoundHandle _victoryContact;
        /// <summary>保存胜利旧时间缩放，供场景流程读取。</summary>
        private float _victoryOldTimeScale;
        /// <summary>保存胜利版本，供场景流程读取。</summary>
        private int _victoryVersion;
        /// <summary>只有本演出启动的剧情才由取消收尾关闭，避免误关其它开发预览。</summary>
        private int _victoryStoryVersion;
        /// <summary>开发GM仅预览表现；不派结算完成、不写剧情进度、不加积分，结束还原活棋。</summary>
        private bool _victoryPreview;
        /// <summary>标记是否首领胜利播放中。</summary>
        public bool IsBossVictoryPlaying
        {
            get; private set;
        }
        /// <summary>读取当前首领胜利阶段，由所属对象在状态变化时更新。</summary>
        public string BossVictoryStage { get; private set; } = "idle";
        /// <summary>跟踪场景流程的最终首领剧情已显示是否成立。</summary>
        public bool FinalBossStoryShown
        {
            get; private set;
        }
        /// <summary>胜利事实先于结算UI到达；立即锁流程，防玩家/AI在演出前点击继续。</summary>
        private void OnBossDefeated(BossDefeatedInfo info)
        {
            if (_disposed || IsBossVictoryPlaying || Screen != GameScreen.Battle)
            {
                return;
            }
            // 真正的章节终局在演出之前记账，避免离开结算或退出时丢掉已获得的收藏。
            RevServices.GetRequired<YayaMemoryProgress>().RecordClear(info.Chapter);
            FinishCampaignChapterCheckpoint(info.Chapter);
            _victoryPreview = false;
            StartVictorySequence(info);
        }
        /// <summary>启动胜利时序。</summary>
        private void StartVictorySequence(BossDefeatedInfo info)
        {
            _victoryInfo = info;
            _victoryBoard = UnityEngine.Object.FindObjectOfType<BoardView>();
            _victoryPresentation = _activePresentation;
            IsBossVictoryPlaying = true;
            _victoryStoryVersion = 0;
            LastError = string.Empty;
            _victoryOldTimeScale = Time.timeScale;
            ++_victoryVersion;
            _victoryRunner ??= new RevSequenceRunner();
            RevMono.AddUpdate(TickVictorySequence, owner: this);
            _victoryHandle = _victoryRunner.Play(BossVictorySequence, this);
        }
        /// <summary>推进胜利时序。</summary>
        private void TickVictorySequence()
        {
            _victoryRunner?.Tick(Time.unscaledDeltaTime);
        }
        /// <summary>提供场景流程中胜利中心的当前值。</summary>
        private Vector3 VictoryCenter
        {
            get
            {
                return _victoryInfo.Position.ToWorldPosition(Consts.CellSize, Consts.BoardOriginOffset) + new Vector3(_victoryInfo.BodySize - 1, _victoryInfo.BodySize - 1, 0) * Consts.CellSize * .5f;
            }
        }
        /// <summary>执行胜利焦点，处理本次场景流程操作。</summary>
        private async RevTask VictoryFocusAsync()
        {
            BossVictoryStage = "focus";

            if (_victoryBoard == null || _victoryPresentation == null)
            {
                throw new InvalidOperationException("Boss演出场景接线缺失");
            }
            if (_victoryPreview)
            {
                _victoryBoard.BorrowVictoryBossForPreview(_victoryInfo);
                SetPrepareHidden(true);
            }
            else
            {
                _victoryBoard.PrepareVictoryBoss(_victoryInfo);
            }
            // 轻慢动作只比当前速度慢30%；镜头Tween使用非缩放时间，避免拉近/拉回被倍率再次拖慢。
            Time.timeScale = _victoryOldTimeScale * .7f;
            await VictoryTweenAsync(.4f, value => _victoryPresentation.SetBossFocus(VictoryCenter, _victoryInfo.BodySize, Mathf.SmoothStep(0, 1, value), _victoryInfo.Chapter, 0f, true));
        }
        /// <summary>主将瓦解时按本章取景方向逐渐拉开，先交还棋子，再接棋盘波浪。</summary>
        private async RevTask VictoryDeathAsync()
        {
            BossVictoryStage = "death";
            _victoryBoard.BeginVictoryDeath(_victoryInfo, _victoryPresentation);
            _victorySound = RevSound.Play("BossExit", volume: .33f);
            bool sounded = false;
            await VictoryTweenAsync(_victoryBoard.VictoryDeathSeconds, value =>
            {
                _victoryBoard.SetVictoryDeathProgress(value);
                _victoryPresentation.SetBossFocus(VictoryCenter, _victoryInfo.BodySize, 1f, _victoryInfo.Chapter, value, true);
                if (!sounded && BossPortraitShot.ContactAt(_victoryInfo.Chapter, true, value) is string cue)
                {
                    sounded = true;
                    _victoryContact = RevSound.Play(cue, volume: .34f);
                }
            });
            _victoryBoard.ReleaseVictoryBoss();
            Time.timeScale = _victoryOldTimeScale;
        }
        /// <summary>执行胜利波次，处理本次场景流程操作。</summary>
        private async RevTask VictoryWaveAsync()
        {
            BossVictoryStage = "wave";
            await VictoryTweenAsync(1.7f, value =>
            {
                _victoryPresentation.SetBossFocus(VictoryCenter, _victoryInfo.BodySize, 1f - Mathf.SmoothStep(0, 1, Mathf.Clamp01(value * 4)), _victoryInfo.Chapter, 1f, true);
                _victoryBoard.SetVictoryBoardWave(value, VictoryCenter);
            });
            _victoryBoard.ClearVictoryBoardWave();
            // 胜利弹幕也只在镜头回到棋盘全景之后显示。
            _victoryPresentation.ClearBossFocus();
        }
        /// <summary>执行胜利横幅，处理本次场景流程操作。</summary>
        private async RevTask VictoryBannerAsync()
        {
            BossVictoryStage = "banner-loading";
            int version = _victoryVersion;
            await RevServices.GetRequired<GameSpriteAtlasService>().PreloadAsync(new[] { "UIMenus", "UIBattle" });
            CheckVictoryVersion(version);
            BossDefeatedInfo snapshot = _victoryInfo;
            BossVictoryPanel panel = await RevUI.OpenAsync<BossVictoryPanel, BossDefeatedInfo>(snapshot);

            if (version != _victoryVersion || _disposed)
            {
                // 资源加载可能晚于取消；仅关闭携带本次事实快照的实例，不能关闭下一次演出。
                if (panel != null && ReferenceEquals(panel.Data, snapshot))
                {
                    RevUI.Close(panel);
                }
                throw new OperationCanceledException("Boss弹幕请求已过期");
            }
            CheckVictoryVersion(version);

            if (panel == null)
            {
                throw new InvalidOperationException("Boss积分弹幕加载失败");
            }
            BossVictoryStage = "banner";
            await VictoryTweenAsync(2.2f, _ => { });
            RevUI.Close<BossVictoryPanel>();
        }
        /// <summary>返回场景流程的胜利剧情结果。</summary>
        private async RevTask VictoryStoryAsync()
        {
            if (_victoryPreview)
            {
                return;
            }
            BossVictoryStage = "story";
            int version = _victoryVersion;
            PlayStory("boss_after_" + _victoryInfo.Chapter, null);
            _victoryStoryVersion = _storyVersion;
            while (IsStoryPlaying)
            {
                CheckVictoryVersion(version);
                await RevTask.Yield();
            }
            CheckVictoryVersion(version);

            if (!string.IsNullOrEmpty(LastError))
            {
                throw new InvalidOperationException(LastError);
            }
            if (_victoryInfo.Chapter == Consts.ChapterCount)
            {
                FinalBossStoryShown = true;
            }
        }

        /// <summary>每次只拥有一个表现Tween，非缩放时间避免慢动作把序列变成无限等待；版本检查阻止取消后提交。</summary>
        private async RevTask VictoryTweenAsync(float seconds, Action<float> update)
        {
            int version = _victoryVersion;
            float progress = 0;
            Tween tween = DOTween.To(() => progress, value => { progress = value; update(value); }, 1f, seconds).SetUpdate(true).SetEase(Ease.Linear);
            _victoryTween = tween;
            while (tween.IsActive() && tween.IsPlaying())
            {
                CheckVictoryVersion(version);
                await RevTask.Yield();
            }
            CheckVictoryVersion(version);

            if (progress < .999f)
            {
                throw new InvalidOperationException("Boss演出动画被提前停止");
            }
            if (ReferenceEquals(_victoryTween, tween))
            {
                _victoryTween = null;
            }
        }
        /// <summary>检查胜利版本，将不符合规则的情况汇报给调用方。</summary>
        private void CheckVictoryVersion(int version)
        {
            if (_disposed || !IsBossVictoryPlaying || version != _victoryVersion)
            {
                throw new OperationCanceledException("Boss演出已取消");
            }
        }

        /// <summary>finally即时清理，只停止本演出创建的动画，不使用KillAll/全局序列清空。</summary>
        private void CleanupVictoryVisuals()
        {
            _victoryTween?.Kill(false);
            _victoryTween = null;
            RevSound.Stop(_victorySound);
            RevSound.Stop(_victoryContact);
            _victoryContact = default;
            _victorySound = default;
            RevSound.Unload("BossExit");
            Time.timeScale = _victoryOldTimeScale;

            if (_victoryPresentation != null)
            {
                _victoryPresentation.ClearBossFocus();
            }
            if (_victoryBoard != null)
            {
                _victoryBoard.ReleaseVictoryBoss();
                _victoryBoard.ClearVictoryBoardWave();
            }
            RevUI.Close<BossVictoryPanel>();

            if (_victoryPreview)
            {
                SetPrepareHidden(false);
            }
        }
        /// <summary>完成胜利。</summary>
        private void FinishVictory(bool success)
        {
            if (!IsBossVictoryPlaying)
            {
                return;
            }
            IsBossVictoryPlaying = false;
            BossVictoryStage = success ? "completed" : "cancelled";
            RevMono.RemoveUpdate(TickVictorySequence);

            if (!success && !_disposed)
            {
                RevLog.Warn("Boss演出未完整播放，已恢复视觉并开放真实结算", "RevGame");

                if (_victoryStoryVersion != 0 && _storyVersion == _victoryStoryVersion)
                {
                    CancelStory();
                }
            }

            BossDefeatedInfo info = _victoryInfo;
            bool preview = _victoryPreview;
            _victoryPreview = false;
            _victoryBoard = null;
            _victoryPresentation = null;
            _victoryInfo = null;

            if (!_disposed && !preview && info != null && Screen == GameScreen.Battle)
            {
                RevEvent.DispatchEvent<BossDefeatedInfo>(Events.BossVictoryPresentationFinished, info);
            }
        }
        /// <summary>取消首领胜利。</summary>
        private void CancelBossVictory()
        {
            if (!IsBossVictoryPlaying)
            {
                return;
            }
            ++_victoryVersion;
            _victoryHandle.Stop();
            _victoryRunner?.Tick(0);
        }
    }
}
