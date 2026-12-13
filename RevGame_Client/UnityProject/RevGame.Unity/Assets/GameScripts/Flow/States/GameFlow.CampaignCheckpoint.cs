using System;
using RevGame.Core;
using RevGame.Services;
using RevGame.UI;
using Revolution;

namespace RevGame.Flow
{
    /// <summary>负责选关决策、场景交接的存档提交点与挑战结束。棋局序列化和规则验证由各自服务执行。</summary>
    public sealed partial class GameFlow
    {
        /// <summary>每章一个续档槽，和已通关收藏、历史积分分开。</summary>
        private readonly CampaignCheckpointStore _campaignCheckpoints = new CampaignCheckpointStore();
        /// <summary>本次选章或跨章覆盖确认框的归属，等待和打开期间都挡住重复输入。</summary>
        private GameConfirmation _campaignChoice;
        /// <summary>正在进行的这趟正式挑战编号。教学预览和开发直达开局没有正式编号。</summary>
        private string _campaignAttempt;
        /// <summary>本次进场时待消费的备战快照，新开挑战为空。</summary>
        private CampaignRoundCheckpoint _campaignResume;
        /// <summary>新 Battle 域的第一份开局，成功交接前只暂存在内存，场景失败仍保留前一份好档。</summary>
        private CampaignRoundCheckpoint _campaignEntryCheckpoint;
        /// <summary>首次实操教学完成后将要接管的普通首回合。教学预览不会提交。</summary>
        private CampaignRoundCheckpoint _tutorialRoundCheckpoint;
        /// <summary>从备份恢复时下一次写入保留仍可读取的备份。</summary>
        private bool _campaignKeepBackup;
        /// <summary>已交付章节的快照写入失败时保留待重试值，退出提示读取真实主档。</summary>
        private CampaignRoundCheckpoint _campaignSaveRetry;
        /// <summary>首次测试启动的隔离进度也隔离远征续档，不接触磁盘上的个人记录。</summary>
        private static bool CampaignIsolated => RevServices.GetRequired<StoryProgress>().IsIsolated;

        /// <summary>玩家选章时先核对资格和存档，再用项目通用的二次确认提交实际选择。</summary>
        internal bool RequestCampaignChapter(int chapter)
        {
            if (!CanEnterCampaignChapter(chapter))
            {
                return false;
            }
            var slot = _campaignCheckpoints.Read(chapter, CampaignIsolated);
            if (slot.checkpoint != null)
            {
                _campaignChoice = new GameConfirmation($"第 {chapter} 章有续档",
                    $"已保存到第 {slot.checkpoint.round} 回合的备战开局。读取可从该回合继续。\n重新开始会在本章第 1 回合就绪后替换旧档。",
                    "读取存档", "重新开始", () => EnterCampaign(chapter, slot), () => EnterBattle(chapter));
            }
            else
            {
                string detail = slot.damaged ? "本章存档无法读取。确认后从第 1 回合重新挑战。"
                    : "本章没有待续存档。确认后从第 1 回合开始。";
                _campaignChoice = new GameConfirmation($"挑战第 {chapter} 章？", detail, "开始挑战", "取消",
                    () => EnterBattle(chapter));
            }
            return true;
        }

        /// <summary>普通新开和恢复均通过选关门禁，不能在战斗加载过程中抢占另一份入场请求。</summary>
        private bool CanEnterCampaignChapter(int chapter)
        {
            if (_disposed || IsGameplayBlocked || Screen != GameScreen.LevelSelect)
            {
                LastError = "请先打开选关界面";
                return false;
            }
            if (chapter < 1 || chapter > RevServices.GetRequired<IBattleService>().UnlockedChapter)
            {
                LastError = "这一章尚未解锁";
                return false;
            }
            return true;
        }

        /// <summary>按所选章回和实际通关记录决定是否播剧情。返回 true 表示已接单，进场成功后才写首档。</summary>
        private bool EnterCampaign(int chapter, CampaignCheckpointStore.Slot slot)
        {
            if (!CanEnterCampaignChapter(chapter))
            {
                return false;
            }
            LastError = string.Empty;
            int round = slot?.checkpoint?.round ?? 1;
            if (!PlayCampaignChapterStory(chapter, round, () => BeginCampaignEntry(chapter, slot)))
            {
                BeginCampaignEntry(chapter, slot);
            }
            return true;
        }

        /// <summary>在剧情正常收尾或直接进场时登记挑战。此前取消剧情不消费续档，也不触发场景加载。</summary>
        private void BeginCampaignEntry(int chapter, CampaignCheckpointStore.Slot slot)
        {
            _campaignAttempt = slot?.attempt ?? Guid.NewGuid().ToString("N");
            _campaignResume = slot?.checkpoint;
            _campaignKeepBackup = slot?.fromBackup == true;
            _campaignEntryCheckpoint = _campaignSaveRetry = null;
            FinalBossStoryShown = false;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            _developmentRoundPending = 0;
#endif
            _chapter = chapter;
            IsTransitioning = true;
            SwitchFromButtonAsync(GameScreen.Battle);
        }

        /// <summary>核对奖励后优先接单转场。首次挑战的下一章在揭幕完成后播放对白，期间禁止重复领奖。</summary>
        internal bool ChooseCampaignReward(int index)
        {
            var battle = RevServices.GetRequired<IBattleService>();
            if (Screen != GameScreen.Battle || IsGameplayBlocked)
            {
                return false;
            }
            if (battle.Phase != GamePhase.Reward || index < 0 || index >= battle.Rewards.Count)
            {
                // 让原服务返回具体拒绝原因。无效输入不会启动剧情或关闭奖励页。
                return battle.ChooseReward(index);
            }
            int chapter = battle.Chapter;
            if (TryStartChapterPassage(battle, chapter + 1, index))
            {
                return true;
            }
            // 已通关并开启重放，或当前没有可绘制的战场时，仍可在旧章上独立播放下一章对白。
            if (!PlayCampaignChapterStory(chapter + 1, 1, () => FinishCampaignReward(battle, chapter, index)))
            {
                return battle.ChooseReward(index);
            }
            // 此时仍处在旧章 Reward，奖励卡的关闭动画显示对勾，剧情等实际退场后再展开。
            RevUI.Close<RewardPanel>();
            return true;
        }

        /// <summary>只供未走转场的章前对白收尾。核对仍在旧章领奖后才提交，避免离场后重复发奖。</summary>
        private void FinishCampaignReward(IBattleService battle, int chapter, int index)
        {
            if (_disposed || Screen != GameScreen.Battle || battle.Chapter != chapter || battle.Phase != GamePhase.Reward)
            {
                return;
            }
            if (!battle.ChooseReward(index))
            {
                ShowStoryFailureAsync(battle.LastError, "远征切章失败");
            }
        }

        /// <summary>当下一章另有挑战存档时，领取奖励前确认是否沿本次挑战覆盖。返回大厅可以从选关读取原存档。</summary>
        internal bool RequestCampaignContinuation(Action confirmed)
        {
            if (_campaignChoice?.IsOpen == true)
            {
                return true;
            }
            var battle = RevServices.GetRequired<IBattleService>();
            int chapter = battle.Chapter;
            if (_campaignAttempt == null || Screen != GameScreen.Battle || battle.Phase != GamePhase.Reward ||
                chapter >= Consts.ChapterCount || IsGameplayBlocked)
            {
                return false;
            }
            var slot = _campaignCheckpoints.Read(chapter + 1, CampaignIsolated);
            if (slot.checkpoint == null && !slot.damaged)
            {
                return false;
            }
            string found = slot.checkpoint == null ? "有一份无法读取的存档" : $"有第 {slot.checkpoint.round} 回合的存档";
            _campaignChoice = new GameConfirmation($"第 {chapter + 1} 章{found}",
                "继续本局将在下一章第 1 回合备战就绪后替换该存档。返回大厅可保留原档，并从选关读档。",
                "继续本局", "返回大厅", () =>
                {
                    if (Screen == GameScreen.Battle && battle.Chapter == chapter && battle.Phase == GamePhase.Reward)
                    {
                        confirmed();
                    }
                }, () => ReturnHome());
            return true;
        }

        /// <summary>准备态事件先摘取实际手牌和棋盘。第一份文件等新场景交接成功再写，章内推进可当场提交。</summary>
        private void OnCampaignCheckpointReady(int round)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            if (_roundDevelopmentEntering)
            {
                return;
            }
#endif
            if (Screen != GameScreen.Battle || (_campaignAttempt == null && (!IsTutorialActive || _tutorialReplay)))
            {
                return;
            }
            try
            {
                var checkpoint = ((BattleService)RevServices.GetRequired<IBattleService>()).CaptureCampaignRound();
                if (IsTutorialActive)
                {
                    _tutorialRoundCheckpoint = checkpoint;
                }
                else if (IsTransitioning)
                {
                    _campaignEntryCheckpoint = checkpoint;
                }
                else
                {
                    SaveCampaignCheckpoint(checkpoint);
                }
            }
            catch (InvalidOperationException error)
            {
                RevLog.Warn("远征开局快照未建立：" + error.Message, "RevGame");
            }
        }

        /// <summary>首屏、资源和域均已交付才允许覆盖上次的续档，失败的入场丢弃自己的候选。</summary>
        private void FinishCampaignCheckpointEntry(bool succeeded)
        {
            CampaignRoundCheckpoint checkpoint = _campaignEntryCheckpoint;
            _campaignEntryCheckpoint = null;
            if (!succeeded)
            {
                EndCampaignCheckpointSession();
            }
            else if (checkpoint != null)
            {
                SaveCampaignCheckpoint(checkpoint);
            }
        }

        /// <summary>首次教学正常完成后把第一章纳入续档。若已有同章的挑战，按选关流程保留该旧档。</summary>
        private void StartTutorialCampaignCheckpoint()
        {
            CampaignRoundCheckpoint start = _tutorialRoundCheckpoint;
            _tutorialRoundCheckpoint = null;
            if (start == null)
            {
                return;
            }
            var prior = _campaignCheckpoints.Read(start.chapter, CampaignIsolated);
            if (prior.checkpoint == null && !prior.damaged)
            {
                _campaignAttempt = Guid.NewGuid().ToString("N");
                SaveCampaignCheckpoint(start);
            }
        }

        /// <summary>使用框架原子写入。写盘失败保留此前可用的文件与最新候选，允许退出时重试。</summary>
        private void SaveCampaignCheckpoint(CampaignRoundCheckpoint checkpoint)
        {
            if (_campaignAttempt == null)
            {
                return;
            }
            try
            {
                _campaignCheckpoints.Save(_campaignAttempt, checkpoint, CampaignIsolated, _campaignKeepBackup);
                _campaignKeepBackup = false;
                _campaignSaveRetry = null;
            }
            catch (Exception error) when (error is System.IO.IOException || error is System.IO.InvalidDataException
                || error is UnauthorizedAccessException || error is ArgumentException)
            {
                _campaignSaveRetry = checkpoint;
                RevLog.Warn("远征备战存档未能写入：" + error.Message, "RevGame");
            }
        }

        /// <summary>首领胜利事实成立时封存该章，不等待演出播完，也不抹去通关与奖励记录。</summary>
        private void FinishCampaignChapterCheckpoint(int chapter)
        {
            if (_campaignAttempt == null)
            {
                return;
            }
            if (_campaignSaveRetry?.chapter == chapter)
            {
                _campaignSaveRetry = null;
            }
            try
            {
                _campaignCheckpoints.Complete(chapter, _campaignAttempt, CampaignIsolated);
            }
            catch (Exception error) when (error is System.IO.IOException || error is System.IO.InvalidDataException
                || error is UnauthorizedAccessException || error is ArgumentException)
            {
                RevLog.Warn("远征通关档未能封存：" + error.Message, "RevGame");
            }
        }

        /// <summary>用已实际可读的文件解释离场后的恢复位置，不能向玩家承诺尚未写好的回合。</summary>
        private string DescribeCampaignReturn(int chapter)
        {
            if (_campaignSaveRetry?.chapter == chapter)
            {
                SaveCampaignCheckpoint(_campaignSaveRetry);
            }
            var slot = _campaignCheckpoints.Read(chapter, CampaignIsolated);
            if (slot.checkpoint != null)
            {
                return $"已保存至第 {slot.checkpoint.round} 回合。下次可从该回合的备战开局继续。";
            }
            return slot.damaged ? "本章存档无法读取。" : "本章目前没有待续挑战存档。";
        }

        /// <summary>清理本次战场持有的选择和候选，回到大厅不删除任何有效章节文件。</summary>
        private void EndCampaignCheckpointSession()
        {
            if (_campaignSaveRetry != null)
            {
                SaveCampaignCheckpoint(_campaignSaveRetry);
            }
            DismissCampaignChoice();
            _campaignAttempt = null;
            _campaignResume = _campaignEntryCheckpoint = _tutorialRoundCheckpoint = _campaignSaveRetry = null;
            _campaignKeepBackup = false;
        }

        /// <summary>宿主离场时关闭本次弹窗，不执行玩家尚未提交的读取或重开。</summary>
        private void DismissCampaignChoice()
        {
            _campaignChoice?.Dispose();
            _campaignChoice = null;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>开发态读取正式选关所用的状态，不打开窗口或修改存档。</summary>
        internal System.Collections.Generic.Dictionary<string, object> CampaignCheckpointStatus(int chapter)
        {
            var slot = _campaignCheckpoints.Read(chapter, CampaignIsolated);
            return new System.Collections.Generic.Dictionary<string, object>
            {
                ["chapter"] = chapter,
                ["savedRound"] = slot.checkpoint?.round ?? 0,
                ["damaged"] = slot.damaged,
                ["backup"] = slot.fromBackup,
                ["isolated"] = CampaignIsolated,
                ["choiceVisible"] = _campaignChoice?.IsVisible == true,
                ["choiceConfirm"] = _campaignChoice?.IsVisible == true ? _campaignChoice.ConfirmLabel : null,
                ["choiceCancel"] = _campaignChoice?.IsVisible == true ? _campaignChoice.CancelLabel : null
            };
        }

        /// <summary>在隔离选关中复用玩家的读取入口，禁止诊断命令改变个人存档。</summary>
        internal bool ResumeCampaignForCheck(int chapter)
        {
            if (!CampaignIsolated || !CanEnterCampaignChapter(chapter))
            {
                return false;
            }
            var slot = _campaignCheckpoints.Read(chapter, true);
            return slot.checkpoint != null && EnterCampaign(chapter, slot);
        }
#endif
    }
}
