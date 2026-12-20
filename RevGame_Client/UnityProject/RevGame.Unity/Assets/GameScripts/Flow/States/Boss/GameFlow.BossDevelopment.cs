// 六章章回直达属于开发流程入口，复用 GameFlow 场景交割和 BattleService 真实配置。
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using RevGame.Core;
using RevGame.Data;
using RevGame.Services;
using Revolution;

namespace RevGame.Flow
{
    /// <summary>本部分集中实现游戏流程中的首领开发相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class GameFlow
    {
        /// <summary>只允许在隔离测试首页设置固定种子，避免测试配置影响正式存档或已开始的关卡。</summary>
        public void SetBalanceTestSeed(int seed)
        {
            if (!RevServices.GetRequired<StoryProgress>().IsIsolated || Screen != GameScreen.Home || IsGameplayBlocked)
            {
                throw new System.InvalidOperationException("固定种子需要隔离测试首页");
            }
            ((BattleService)RevServices.GetRequired<IBattleService>()).SetBalanceTestSeed(seed);
        }
        /// <summary>
        /// 隔离 GM 从首页按正常解锁规则进章。打开选关只表示接单，必须等本次界面交付后才可进入战场。
        /// 由调用者继续等待目标玩法；中途被取消或重开选关，旧请求不再拥有进入权限。
        /// </summary>
        public async RevTask EnterCampaignForCheckAsync(int chapter, System.Action checkCancellation = null)
        {
            if (!RevServices.GetRequired<StoryProgress>().IsIsolated)
            {
                throw new System.InvalidOperationException("普通章节验收需要隔离会话");
            }
            double deadline = UnityEngine.Time.realtimeSinceStartupAsDouble + 35;
            int generation = MenuOpenCount;
            foreach (GameScreen page in new[] { GameScreen.Home, GameScreen.LevelSelect })
            {
                while (true)
                {
                    checkCancellation?.Invoke();
                    if (_disposed || Screen != page || MenuOpenCount != generation)
                    {
                        throw new System.OperationCanceledException("验收等待期间已离开原页面");
                    }
                    if (!string.IsNullOrEmpty(MenuError))
                    {
                        throw new System.InvalidOperationException(MenuError);
                    }
                    if (!IsGameplayBlocked)
                    {
                        break;
                    }
                    if (UnityEngine.Time.realtimeSinceStartupAsDouble >= deadline)
                    {
                        throw new System.TimeoutException("远征验收等待页面交付超时：" + page);
                    }
                    await RevTask.Yield();
                }
                if (page == GameScreen.Home)
                {
                    if (!OpenLevels())
                    {
                        throw new System.InvalidOperationException(LastError);
                    }
                    generation = MenuOpenCount;
                }
            }
            if (!EnterBattle(chapter))
            {
                throw new System.InvalidOperationException(LastError);
            }
        }

        /// <summary>开发启动装配提供自动化运行状态，流程只读取状态以避免两类测试入口争用。</summary>
        internal System.Func<bool> IsAutomationRunningForDevelopment { get; set; }

        /// <summary>直达期间阻止其它操作抢入，范围包括从旧战场退出和进入目标战场。</summary>
        private bool _roundDevelopmentEntering;
        /// <summary>待 Battle 域消费的开发回合号。零表示普通开章，消费、失败或普通开章时清零。</summary>
        private int _developmentRoundPending;
        /// <summary>供已发布的 Boss 就绪指令查询共用的直达状态。为真表示仍在交割。</summary>
        public bool IsBossDevelopmentEntering
        {
            get
            {
                return _roundDevelopmentEntering;
            }
        }
        /// <summary>原 Boss GM 保留直达能力。接受请求后调用方等待棋盘和演出就绪。</summary>
        public bool EnterBossChapterForDevelopment(int chapter)
        {
            return EnterChapterRoundForDevelopment(chapter, Balance.BossRoundIndex);
        }

        /// <summary>按真实配置进入指定章回。接单后重开测试战役，保留首通与教学的原始存档状态。</summary>
        internal bool EnterChapterRoundForDevelopment(int chapter, int round)
        {
            if (_disposed || IsTransitioning || _roundDevelopmentEntering || IsAudioSettingsVisible || _loading != null)
            {
                LastError = "请等待当前过场完成或关闭设置后再进入目标章回";
                return false;
            }
            if (!_startupComplete || !GameConfig.IsLoaded || Screen == GameScreen.Exit)
            {
                LastError = "请先等待游戏完成启动";
                return false;
            }
            if (chapter < 1 || chapter > Consts.ChapterCount || round < 1 || round > Balance.BossRoundIndex)
            {
                LastError = "章回超出配置范围";
                return false;
            }
            if (IsAutomationRunningForDevelopment?.Invoke() == true)
            {
                LastError = "自动化流程仍在运行，请先停止它";
                return false;
            }
            var target = LevelCatalog.GetRound(chapter, round);
            if (target == null || (round == Balance.BossRoundIndex && !target.IsBoss))
            {
                LastError = "目标章回没有有效配置";
                return false;
            }
            // 只取消过场展示，随后由正式场景流程关闭旧域并清理资源。
            CancelChapterPassage();
            CancelStory();
            CancelBossVictory();
            CancelBossIntro();
            FinalBossStoryShown = false;
            IsTutorialActive = false;
            _tutorialReplay = false;
            _roundDevelopmentEntering = true;
            _developmentRoundPending = 0;
            LastError = string.Empty;
            IsTransitioning = true;
            EnterChapterRoundAsync(chapter, round);
            return true;
        }
        /// <summary>已经在战场时先正常退场，再由新 Battle 域消费回合号。失败或退出时归还互斥状态。</summary>
        private async void EnterChapterRoundAsync(int chapter, int round)
        {
            try
            {
                if (Screen == GameScreen.Battle)
                {
                    await SwitchSceneAsync(GameScreen.Home);

                    if (_disposed || !string.IsNullOrEmpty(LastError))
                    {
                        return;
                    }
                }

                _chapter = chapter;
                _developmentRoundPending = round;
                IsTransitioning = true;
                await SwitchSceneAsync(GameScreen.Battle);
            }
            catch (System.Exception error)
            {
                if (!_disposed)
                {
                    LastError = "章回进入失败：" + error.Message;
                    RevLog.Exception(error, "章回直达流程未完成", "RevGame");
                }
            }
            finally
            {
                _developmentRoundPending = 0;
                _roundDevelopmentEntering = false;

                if (!_disposed)
                {
                    IsTransitioning = false;
                }
            }
        }
    }
}
#endif
