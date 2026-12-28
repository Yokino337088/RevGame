#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System.Collections.Generic;
using RevGame.Flow;
using GameScreen = RevGame.Core.GameScreen;
using RevGame.Pvp;
using RevGame.Services;
using Revolution;
using UnityEngine;

namespace RevGame.Bootstrap
{
    /// <summary>剧情/教程自动化契约。查询无副作用，动作复用玩家入口；Bootstrap成对注册与注销。</summary>
    public static class StoryAutomationCommands
    {
        /// <summary>保存所有者，供诊断用例读取。</summary>
        private static readonly object Owner = new object();
        /// <summary>保存积分隔离，供诊断用例读取。</summary>
        private static System.IDisposable _scoreIsolation;
        /// <summary>空状态使用的固定文字或标识。</summary>
        private const string Empty = "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}";
        /// <summary>将本模块的处理入口登记到对应服务。</summary>
        public static void Register()
        {
            // 教学已在真实战斗中运行，测试会产生积分；租用服务已有隔离区，退出时释放，不碰生产存档。
            if (RevServices.GetRequired<StoryProgress>().IsIsolated)
            {
                _scoreIsolation = ((BattleService)RevServices.GetRequired<IBattleService>()).BeginScorePreview();
            }
            RevRuntimeAutomation.Register("board.magic.state", "只读棋盘格面、落点合法性、眼睛帧和章节租约", Empty, _ =>
            {
                var board = Object.FindObjectOfType<RevGame.View.BoardView>();
                return board == null ? null : board.MagicSnapshot();
            }, readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("campaign.ground-geometry-check", "对照远征警示格、Boss 预警命中、方形寻靶和格面坐标的结果与 CPU 用时",
                Empty, _ => CampaignGroundGeometryChecks.Run(), owner: Owner);
#if UNITY_EDITOR
            RevRuntimeAutomation.Register("campaign.boss-rotation", "隔离Boss准备回合：在真实开战后验收本章十招、声音及下一圈首招",
                Empty, _ => new BossRotationPlayCheck(), owner: Owner);
            // 回归章间交接时只缩短击杀过程。伤害、胜负、收尾剧情和领奖仍走正式链路。
            RevRuntimeAutomation.Register("story.boss-last-hit-fixture", "仅隔离Play：在Boss战中提交真实最后一击", Empty, _ =>
                Accepted(((BattleService)RevServices.GetRequired<IBattleService>()).DefeatBossForVictoryCheck()), owner: Owner);
            RevRuntimeAutomation.Register("board.magic.eye-fixture", "仅隔离Play：装配双方真实眼位，供眨眼表现验收", Empty, _ =>
            {
                var flow = RevServices.GetRequired<GameFlow>();

                if (!RevServices.GetRequired<StoryProgress>().IsIsolated || flow.IsGameplayBlocked || flow.Screen != RevGame.Core.GameScreen.Battle)
                {
                    throw new System.InvalidOperationException("需要隔离进度、无剧情过场的战斗界面");
                }
                return Accepted(((BattleService)RevServices.GetRequired<IBattleService>()).LoadEyeScenario());
            }, owner: Owner);
#endif
            RevRuntimeAutomation.Register("story.state", "查询剧情、教学与隔离进度", Empty, _ => State(), readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("story.chapter-passage", "只读远征章间纸片、背景、格面、待播及当前对白和输入门禁",
                Empty, _ => RevServices.GetRequired<GameFlow>().ChapterPassageState(), readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("story.campaign-preferences-check", "用临时键核对章间转场范围、首回合对白资格和重放设置保存",
                Empty, _ => StoryProgress.CheckCampaignStoryPreferences(), owner: Owner);
            // 诊断只读主线程计数，业务循环不扫描对象、不分配报告。
#if UNITY_EDITOR
            RevRuntimeAutomation.Register("game.menu-trim", "仅隔离大厅演练菜单低内存回收", Empty,
                _ => Accepted(RevServices.GetRequired<GameFlow>().TrimMenuForCheck()), owner: Owner);
#endif

            RevRuntimeAutomation.Register("game.lifetime.state", "读取作用域、过期 UI 与借用、门禁超时和资源计数",
                Empty, _ => LifetimeState(), readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("game.lifetime.check", "隔离对象池 ABA、借出重入和提前结案测试",
                Empty, _ => CheckLifetime(), owner: Owner);

            RevRuntimeAutomation.Register("game.snapshot", "只读当前流程、模拟帧、隔离标记和本模式的真实业务摘要",
                Empty, _ => GameSnapshot(), readOnly: true, owner: Owner);
            const string waitSchema = "{\"type\":\"object\",\"properties\":{\"screen\":{\"type\":\"string\",\"maxLength\":48},\"timeoutSeconds\":{\"type\":\"number\",\"minimum\":0.01,\"maximum\":3600}},\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("game.wait-ready", "在游戏侧等待真实页面就绪，返回同一次快照，默认超时 15 秒",
                waitSchema, json => WaitReady(JsonUtility.FromJson<WaitOptions>(json)), readOnly: true, owner: Owner);
            RevRuntimeAutomation.BindReadyWait("game.snapshot", "game.wait-ready", Owner);

            const string roundSchema = "{\"type\":\"object\",\"properties\":{\"chapter\":{\"type\":\"integer\",\"minimum\":1},\"round\":{\"type\":\"integer\",\"minimum\":1}},\"required\":[\"chapter\",\"round\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("campaign.round.ready", "只读指定章回的真实准备状态，可等待 ready=true", roundSchema, json =>
            {
                var args = JsonUtility.FromJson<CampaignRoundArgs>(json);
                return GameGmCommands.CampaignRoundReadiness(args.chapter, args.round);
            }, readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("campaign.board", "只读当前章回、计时、手牌和活棋的结构化数据", Empty, _ =>
                GameGmCommands.CampaignBoardState(), readOnly: true, owner: Owner);
            string checkpointSchema = "{\"type\":\"object\",\"properties\":{\"chapter\":{\"type\":\"integer\",\"minimum\":1,\"maximum\":" + RevGame.Core.Consts.ChapterCount + "}},\"required\":[\"chapter\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("campaign.checkpoint.state", "只读逐章续档状态和当前确认框，savedRound 为 0 表示无可用续档",
                checkpointSchema, json => RevServices.GetRequired<GameFlow>().CampaignCheckpointStatus(JsonUtility.FromJson<CampaignChapterArgs>(json).chapter),
                readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("campaign.checkpoint.resume", "仅隔离选关：用真实续档进入指定章节",
                checkpointSchema, json => Accepted(RevServices.GetRequired<GameFlow>().ResumeCampaignForCheck(JsonUtility.FromJson<CampaignChapterArgs>(json).chapter)),
                owner: Owner);
            const string cardSchema = "{\"type\":\"object\",\"properties\":{\"cardId\":{\"type\":\"integer\",\"minimum\":1}},\"required\":[\"cardId\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("campaign.card.legal", "从真实准备规则查询这张牌所有可用格，不改选牌状态", cardSchema, json =>
                GameGmCommands.CampaignLegalCells(JsonUtility.FromJson<CampaignCardArgs>(json).cardId), readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("yaya.portrait-bundles", "只读鸦鸦差分的图集租约与实际已加载 AB", Empty, _ =>
                RevServices.GetRequired<RevGame.View.GameSpriteAtlasService>().PortraitSnapshot(), readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("story.next", "直接推进到下一句，玩家点击效果通过 ui.click 验证", Empty, _ => new Dictionary<string, object> { ["accepted"] = RevServices.GetRequired<GameFlow>().AdvanceStory() }, owner: Owner);
            RevRuntimeAutomation.Register("story.skip", "与右上角跳过按钮共用正式剧情收尾", Empty, _ => new Dictionary<string, object> { ["accepted"] = RevServices.GetRequired<GameFlow>().SkipStory() }, owner: Owner);
            RevRuntimeAutomation.Register("story.yaya-state", "只读鸦鸦立绘/表情、全屏背景、层级与文本布局", Empty, _ => RevGame.UI.StoryPanel.YayaSnapshot(), readOnly: true, owner: Owner);
            const string backgroundSchema = "{\"type\":\"object\",\"properties\":{\"chapter\":{\"type\":\"integer\",\"minimum\":1,\"maximum\":6}},\"required\":[\"chapter\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("story.background-refs", "只读指定章节原画与材质的引用数，核对独立预览关闭后归还", backgroundSchema, json =>
            {
                int chapter = JsonUtility.FromJson<BackgroundArgs>(json).chapter;
                var style = RevGame.View.GamePresentation.DefaultBackgroundStyle(chapter);
                int textureRefs = chapter == 1
                    ? RevResManager.GetRefCount(RevResPath.Atlases, RevGame.View.GameSpriteAtlasService.TutorialAtlasName)
                    : RevResManager.GetRefCount(RevGame.View.GamePresentation.ChapterBackgroundRoot, style.textureName);
                return new Dictionary<string, object>
                {
                    ["textureRefs"] = textureRefs,
                    ["materialRefs"] = RevResManager.GetRefCount(RevResPath.Material_Background, style.materialName)
                };
            }, readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("ui.mobile-panels", "只读当前面板的安全设计框和全屏遮罩覆盖", Empty, _ => RevGame.UI.GameMobileLayout.InspectMobilePanels(), readOnly: true, owner: Owner);
            // 只读取当前落屏图层，实际输入命中继续由通用 UI 射线接口核对。
            RevRuntimeAutomation.Register("ui.modal-backdrops", "扫描当前覆盖画面的半透明深色层与透明输入面",
                Empty, _ => RevGame.UI.GameMobileLayout.InspectModalBackdrops(), readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("lobby.yaya-state", "只读StartScene实际场景对象、背景遮罩、待机与HomePanel无旧背景", Empty, _ => LobbySnapshot(), readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("game.background-quality.state", "读取实际画布、大厅原图、转场和围棋菜单的背景材质与采样", Empty, _ => BackgroundQualityState(), readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("lobby.yaya-idle-cycle", "在真实大厅逐帧验收鸦鸦的三次待机循环，返回帧间隔和接缝",
                Empty, _ => new LobbyYayaIdleCycleCheck(), owner: Owner);
#if UNITY_EDITOR
            const string portraitSchema = "{\"type\":\"object\",\"properties\":{\"fixture\":{\"type\":\"string\",\"enum\":[\"none\",\"episode\",\"line\",\"default\"]}},\"required\":[\"fixture\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("story.presentation-preview", "隔离Play修改立绘配置并调用正式播放，cleanup恢复", portraitSchema, json => StoryPresentationPreview.Portrait(JsonUtility.FromJson<PresentationArgs>(json).fixture), owner: Owner);
            const string lobbySchema = "{\"type\":\"object\",\"properties\":{\"offsetY\":{\"type\":\"number\",\"minimum\":-1,\"maximum\":1},\"time\":{\"type\":\"number\",\"minimum\":-1,\"maximum\":60}},\"required\":[\"offsetY\",\"time\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("lobby.presentation-preview", "隔离Play调整构图输入和Shader时钟，不修改资产", lobbySchema, json =>
            {
                PresentationArgs args = JsonUtility.FromJson<PresentationArgs>(json);
                return StoryPresentationPreview.Lobby(args.offsetY, args.time);
            }, owner: Owner);
            RevRuntimeAutomation.Register("story.presentation-cleanup", "还原本次立绘、偏移与Shader时钟预览", Empty, _ => StoryPresentationPreview.Cleanup(), owner: Owner);
#endif
            RevRuntimeAutomation.Register("tutorial.card", "选择练习手牌", Empty, _ => Accepted(RevLogic.Get<TutorialLogic>()?.SelectCard() == true), owner: Owner);
            RevRuntimeAutomation.Register("tutorial.cell", "点击练习棋盘的格子", "{\"type\":\"object\",\"properties\":{\"x\":{\"type\":\"integer\",\"minimum\":0,\"maximum\":8},\"y\":{\"type\":\"integer\",\"minimum\":0,\"maximum\":8}},\"required\":[\"x\",\"y\"],\"additionalProperties\":false}", json =>
            {
                var cell = JsonUtility.FromJson<CellArgs>(json);
                return Accepted(RevLogic.Get<TutorialLogic>()?.ClickCell(cell.x, cell.y) == true);
            }, owner: Owner);
            RevRuntimeAutomation.Register("tutorial.finish", "完成实操后进入第一章", Empty, _ => Accepted(RevServices.GetRequired<GameFlow>().CompleteTutorial()), owner: Owner);
            RevRuntimeAutomation.Register("story.preview", "原地预览对白与篇章背景，不更改战役或存档", "{\"type\":\"object\",\"properties\":{\"id\":{\"type\":\"string\"}},\"required\":[\"id\"],\"additionalProperties\":false}", json =>
                Accepted(RevServices.GetRequired<GameFlow>().PreviewStoryForTest(JsonUtility.FromJson<PreviewArgs>(json).id)), owner: Owner);
        }

        /// <summary>只在明确查询时汇总，计数随脚本域重建清零。</summary>
        private static object LifetimeState()
        {
            GameFlow flow = RevServices.GetRequired<GameFlow>();
            return new Dictionary<string, object>
            {
                ["scope"] = RevScope.CurrentName,
                ["staleUi"] = RevLifetimeDiagnostics.StaleUi,
                ["stalePool"] = RevLifetimeDiagnostics.StalePool,
                ["gateTimeouts"] = RevLifetimeDiagnostics.GateTimeouts,
                ["menuAssetCount"] = flow.MenuAssetCount,
                ["menuFastHits"] = flow.MenuFastHits,
                ["cached"] = RevResManager.CachedCount,
                ["unused"] = RevResManager.UnusedCount,
                ["transitioning"] = flow.IsTransitioning,
                ["menuReady"] = flow.MenuReady,
                ["duelGeneration"] = RevServices.Get<RevGame.Pvp.PvpService>()?.DuelGeneration ?? 0
            };
        }

        /// <summary>使用独立临时实例和交接追踪器制造重入，不能切换玩家场景或清空其它对象池。</summary>
        private static object CheckLifetime()
        {
            var prefab = new GameObject("LifetimeCheck");
            prefab.SetActive(false);
            try
            {
                GameObject first = RevPool.Get(prefab);
                RevPoolLease old = RevPool.CaptureLease(first);
                bool returned = old.TryReturn(0);
                GameObject second = RevPool.Get(prefab);
                RevPoolLease current = RevPool.CaptureLease(second);
                bool protectedReuse = first == second && returned && !old.TryReturn(0) && current.IsCurrent;
                bool released = current.TryReturn(0);

                // 取出回调内立即归还。同一实例不能同时交给外层和空闲池。
                RevPoolCore<object> local = null;
                local = new RevPoolCore<object>("LifetimeProbe", 1, () => new object(), null, value => local.Return(value));
                bool reentry = local.Get() == null && local.IdleCount == 1 && local.ActiveCount == 0;

                // 原交接在覆盖回调内被提前结案，私有清理仍执行，不能再发布旧状态。
                var tracker = new RevSceneHandoffTracker();
                int published = 0;
                int cleaned = 0;
                RevSceneHandoffExecution.Start(tracker, new RevSceneHandoffPlan
                {
                    TargetScene = RevScene.CurrentName,
                    ReadActualState = () => "fixture",
                    Cover = handoff =>
                    {
                        tracker.TryComplete(handoff, RevSceneHandoffStatus.Cancelled, "fixture", true);
                        return RevTask.Completed;
                    },
                    Cleanup = _ =>
                    {
                        cleaned++;
                        return RevTask.Completed;
                    },
                    BeforePublish = (_, status) => published++
                });
                return new Dictionary<string, object>
                {
                    ["reuse"] = protectedReuse, ["released"] = released, ["reentry"] = reentry,
                    ["oldPublications"] = published, ["cleaned"] = cleaned
                };
            }
            finally
            {
                RevPool.DestroyPool(prefab);
                Object.Destroy(prefab);
            }
        }

        /// <summary>只允许等指定界面和有限时间，不接受任意表达式或写入。</summary>
        [System.Serializable]
        private sealed class WaitOptions
        {
            /// <summary>可选目标画面，空字符串表示任意就绪画面。</summary>
            public string screen;
            /// <summary>实时时钟上限，省略时由入口设置默认值。</summary>
            public float timeoutSeconds;
        }

        /// <summary>当前已经就绪时同步交付；未就绪才占用一个有期限的观察名额。</summary>
        private static object WaitReady(WaitOptions options)
        {
            var flow = RevServices.GetRequired<GameFlow>();
            GameScreen? target = null;
            if (!string.IsNullOrEmpty(options.screen))
            {
                if (!System.Enum.TryParse(options.screen, false, out GameScreen screen) || screen.ToString() != options.screen ||
                    !System.Enum.IsDefined(typeof(GameScreen), screen))
                {
                    throw new System.ArgumentException("未知目标界面：" + options.screen);
                }
                target = screen;
            }
            if (CanDeliver(flow, target))
            {
                return GameSnapshot();
            }
            return new ReadyObservation(flow, target, options.timeoutSeconds);
        }

        /// <summary>与快照的 ready 使用同一门禁，不能只靠流程枚举提前判断。</summary>
        private static bool CanDeliver(GameFlow flow, GameScreen? target)
        {
            return !flow.IsTransitioning && !flow.IsGameplayBlocked &&
                (!target.HasValue || flow.Screen == target.Value);
        }

        /// <summary>每次只检查宿主和就绪标记。仅成功、失败或超时时才构造完整业务快照。</summary>
        private sealed class ReadyObservation : RevRuntimeObservation
        {
            /// <summary>创建时的宿主，不能用重启后的新实例补交旧请求。</summary>
            private readonly GameFlow _flow;
            /// <summary>本次约定的画面。</summary>
            private readonly GameScreen? _target;
            /// <summary>等待的截止时间，暂停玩法时仍然生效。</summary>
            private readonly double _deadline;

            /// <summary>按实际时间启动等待，不改变流程与时间倍率。</summary>
            internal ReadyObservation(GameFlow flow, GameScreen? target, float seconds)
            {
                _flow = flow;
                _target = target;
                _deadline = Time.realtimeSinceStartupAsDouble + (seconds > 0 ? seconds : 15);
            }

            /// <summary>宿主替换立即终止；就绪后只读一次真实数据，失败保留原业务错误。</summary>
            public override bool Tick()
            {
                if (!ReferenceEquals(_flow, RevServices.Get<GameFlow>()))
                {
                    Success = false;
                    Message = "等待期间游戏会话已更换";
                    return true;
                }
                bool ready = CanDeliver(_flow, _target);
                if (!ready && string.IsNullOrEmpty(_flow.MenuError) && Time.realtimeSinceStartupAsDouble < _deadline)
                {
                    return false;
                }
                Result = GameSnapshot();
                Success = ready;
                Message = ready ? "页面就绪" : _flow.MenuError ?? "ConditionTimeout";
                return true;
            }
        }

        /// <summary>在 Unity 主线程一次读取实际流程和当前玩法。观察空场景时不创建服务或修改选择。</summary>
        private static Dictionary<string, object> GameSnapshot()
        {
            var flow = RevServices.GetRequired<GameFlow>();
            var screen = flow.Screen;
            var state = new Dictionary<string, object>
            {
                ["scene"] = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name,
                ["screen"] = screen.ToString(),
                ["transitioning"] = flow.IsTransitioning,
                ["blocked"] = flow.IsGameplayBlocked,
                ["error"] = flow.MenuError ?? flow.LastError,
                ["menuReady"] = flow.MenuReady,
                ["menuLease"] = flow.MenuLease,
                ["menuOpenCount"] = flow.MenuOpenCount,
                // 自动化轮询只取当前版本会话的内存快照，文件详情由玩家主动执行的诊断指令查询。
                ["updates"] = flow.Updates.Snapshot(),
                ["isolated"] = RevServices.GetRequired<StoryProgress>().IsIsolated,
                ["frame"] = Time.frameCount,
                ["simulationSeconds"] = Time.timeAsDouble,
                ["ready"] = !flow.IsTransitioning && !flow.IsGameplayBlocked,
                ["campaign"] = null,
                ["endless"] = null,
                ["pvp"] = null,
                ["chapterSelection"] = screen == RevGame.Core.GameScreen.LevelSelect && flow.MenuReady
                    ? RevUI.Get<RevGame.UI.LevelSelectPanel>()?.ArtworkForCheck() : null
            };
            if (screen == RevGame.Core.GameScreen.Battle)
            {
                var battle = RevServices.Get<IBattleService>();
                if (battle != null && battle.Chapter > 0)
                {
                    state["campaign"] = new Dictionary<string, object>
                    {
                        ["chapter"] = battle.Chapter, ["round"] = battle.Round, ["phase"] = battle.Phase.ToString(),
                        ["seconds"] = battle.BattleElapsed, ["boss"] = battle.IsBossRound,
                        ["cardsRemaining"] = battle.CardsRemaining, ["handCount"] = battle.Hand.Count,
                        ["selectedCardId"] = battle.SelectedCardId, ["selectedPieceId"] = battle.SelectedPieceId,
                        ["playerCount"] = battle.PlayerPieces.Count, ["enemyCount"] = battle.EnemyPieces.Count,
                        ["winner"] = battle.LastWinner?.ToString()
                    };
                }
            }
            else if (screen == RevGame.Core.GameScreen.Endless)
            {
                var run = RevServices.Get<RevGame.Endless.EndlessService>()?.Run;
                if (run != null)
                {
                    state["endless"] = new Dictionary<string, object>
                    {
                        ["phase"] = run.phase.ToString(), ["seconds"] = run.seconds, ["level"] = run.level,
                        ["heart"] = run.heart, ["kills"] = run.kills, ["handCount"] = run.hand.Count,
                        ["selectedCard"] = run.selectedCard, ["pendingLevels"] = run.pendingLevels
                    };
                }
            }
            else if (screen == RevGame.Core.GameScreen.Pvp)
            {
                var pvp = RevServices.Get<RevGame.Pvp.PvpService>();
                if (pvp?.Core != null)
                {
                    state["pvp"] = new Dictionary<string, object>
                    {
                        ["phase"] = pvp.Core.Phase.ToString(), ["turn"] = pvp.Core.Turn.ToString(),
                        ["sequence"] = pvp.Core.Sequence, ["mySide"] = pvp.MySide.ToString(), ["connected"] = pvp.Connected,
                        ["winner"] = pvp.Core.Winner.ToString()
                    };
                }
            }
            return state;
        }

        /// <summary>续玩和存档查询共用的 RevMCP 参数。</summary>
        [System.Serializable]
        private sealed class CampaignChapterArgs
        {
            /// <summary>从 1 开始的章节序号。</summary>
            public int chapter;
        }

        /// <summary>查准备界面时的章回预期，数据来自 RevMCP 参数。</summary>
        [System.Serializable]
        private sealed class CampaignRoundArgs
        {
            /// <summary>章号从 1 起，实际范围按当前关卡配置。</summary>
            public int chapter;
            /// <summary>章内回合从 1 起，包括 Boss 回合。</summary>
            public int round;
        }

        /// <summary>合法格查询只接收当前手牌槽的稳定编号。</summary>
        [System.Serializable]
        private sealed class CampaignCardArgs
        {
            /// <summary>手牌的唯一编号，打出或换牌后旧编号不再生效。</summary>
            public int cardId;
        }
        /// <summary>撤销本模块登记的处理入口。</summary>
        public static void Unregister()
        {
#if UNITY_EDITOR
            StoryPresentationPreview.Cleanup();
#endif
            RevRuntimeAutomation.UnregisterAllOf(Owner);
            _scoreIsolation?.Dispose();
            _scoreIsolation = null;
        }
#if UNITY_EDITOR
        /// <summary>开发态预览的输入DTO，参数范围由实时schema限制，不允许传任意资源/路径。</summary>
        [System.Serializable]
        private sealed class PresentationArgs
        {
            /// <summary>保存测试夹具，供诊断用例读取。</summary>
            public string fixture;
            /// <summary>保存偏移 Y，供诊断用例读取。</summary>
            public float offsetY;
            /// <summary>保存时间，供诊断用例读取。</summary>
            public float time;
        }
#endif
        /// <summary>返回诊断用例的已接单结果。</summary>
        private static object Accepted(bool value)
        {
            return new Dictionary<string, object> { ["accepted"] = value };
        }

        /// <summary>只允许查询 1～6 章的固定资源，参数范围由自动化 schema 校验。</summary>
        [System.Serializable]
        private sealed class BackgroundArgs
        {
            /// <summary>保存章节，供诊断用例读取。</summary>
            public int chapter;
        }
        /// <summary>集中保存格子参数所需的数据，供诊断用例在入口或结果中传递。</summary>
        [System.Serializable]
        private sealed class CellArgs
        {
            /// <summary>诊断用例使用的 X 轴坐标。</summary>
            public int x;
            // 诊断用例使用的 Y 轴坐标。
            public int y;
        }
        /// <summary>集中保存预览参数所需的数据，供诊断用例在入口或结果中传递。</summary>
        [System.Serializable]
        private sealed class PreviewArgs
        {
            /// <summary>保存标识，供诊断用例读取。</summary>
            public string id;
        }
        /// <summary>返回诊断用例的总量生命值结果。</summary>
        private static int TotalHp(IReadOnlyList<RevGame.Pieces.Piece> pieces)
        {
            int total = 0;
            foreach (var piece in pieces)
            {
                total += piece.Hp;
            }
            return total;
        }
        /// <summary>只读实际RectTransform边界，检查提示是否侵占可见按钮或状态面板，不修改布局。</summary>
        private static object TutorialLayout()
        {
            var panel = RevUI.Get<RevGame.UI.TutorialPanel>();

            if (panel == null)
            {
                return null;
            }
            var hint = panel.transform.Find("Hint") as RectTransform;
            var hintImage = hint.GetComponent<UnityEngine.UI.Image>();
            var instruction = hint.Find("instruction").GetComponent<UnityEngine.UI.Text>();
            var helper = Object.FindObjectOfType<RevGame.View.HelperView>();
            var focus = panel.transform.Find("focus").GetComponent<UnityEngine.UI.Image>();
            var hintGlow = hint.Find("hintGlow")?.GetComponent<UnityEngine.UI.Image>();
            var corners = new Vector3[4];
            hint.GetWorldCorners(corners);
            Rect box = Rect.MinMaxRect(corners[0].x, corners[0].y, corners[2].x, corners[2].y);
            var overlaps = new List<string>();
            foreach (var canvas in new Component[] { RevUI.Get<RevGame.UI.PreparePanel>(), RevUI.Get<RevGame.UI.BattleHudPanel>() })
            {
                if (canvas == null)
                {
                    continue;
                }
                foreach (var rect in canvas.GetComponentsInChildren<RectTransform>())
                {
                    if (!rect.gameObject.activeInHierarchy || (rect.GetComponent<UnityEngine.UI.Button>() == null && rect.name != "infoPlate"))
                    {
                        continue;
                    }
                    rect.GetWorldCorners(corners);

                    if (box.Overlaps(Rect.MinMaxRect(corners[0].x, corners[0].y, corners[2].x, corners[2].y)))
                    {
                        overlaps.Add(rect.name);
                    }
                }
            }
            bool textFits = true;
            foreach (var label in hint.GetComponentsInChildren<UnityEngine.UI.Text>())
            {
                // 使用真实字体排版后的首选高度，避免矩形不重叠却把标题/正文裁没了。
                var settings = label.GetGenerationSettings(label.rectTransform.rect.size);
                settings.fontSize = label.resizeTextForBestFit ? label.cachedTextGenerator.fontSizeUsedForBestFit : label.fontSize;
                float required = label.cachedTextGeneratorForLayout.GetPreferredHeight(label.text, settings) / label.pixelsPerUnit;

                if (required > label.rectTransform.rect.height + 1f)
                {
                    textFits = false;
                }
            }
            return new Dictionary<string, object>
            {
                ["textFits"] = textFits,
                ["overlapCount"] = overlaps.Count,
                ["overlaps"] = overlaps,
                ["width"] = hint.rect.width,
                ["height"] = hint.rect.height,
                ["backgroundSprite"] = hintImage.overrideSprite == null ? "" : hintImage.overrideSprite.name.Replace("(Clone)", ""),
                ["backgroundTextureBound"] = hintImage.mainTexture != null && hintImage.mainTexture != Texture2D.whiteTexture,
                ["instructionBold"] = instruction.fontStyle == FontStyle.Bold,
                ["title"] = hint.Find("progress").GetComponent<UnityEngine.UI.Text>().text,
                ["helperVisible"] = helper != null,
                ["helperSpeechVisible"] = helper != null && helper.SpeechVisible,
                ["shader"] = focus.material.shader.name,
                ["hintHighlight"] = hintGlow != null && hintGlow.isActiveAndEnabled && hintGlow.material.shader.name == "RevGame/UI/SlimeTutorialHighlight",
                ["focusWidth"] = focus.material.GetFloat("_Width"),
                ["pulseDepth"] = focus.material.GetFloat("_PulseDepth"),
                ["fill"] = focus.material.GetFloat("_Fill"),
                ["fontSize"] = instruction.fontSize,
                ["supported"] = focus.material.shader.isSupported,
                ["raycast"] = focus.raycastTarget,
                ["focusVisible"] = focus.enabled
            };
        }
        /// <summary>汇总诊断用例当前可观察的状态，供诊断或显示读取。</summary>
        private static object State()
        {
            var flow = RevServices.GetRequired<GameFlow>();
            var progress = RevServices.GetRequired<StoryProgress>();
            var battle = RevServices.GetRequired<IBattleService>();
            var boardView = Object.FindObjectOfType<RevGame.View.BoardView>();
            bool boardHiddenByStory = boardView != null && boardView.StoryPresentationHidden;
            var lesson = RevLogic.Get<TutorialLogic>();
            var panel = RevUI.Get<RevGame.UI.StoryPanel>();
            var view = panel == null ? null : panel.GetComponentInChildren<RevGame.UI.StoryView>();
            // 正式Player固定走AB；编辑器开关只在编辑器定义，开发包不能直接引用。
            bool abMode = true;
#if UNITY_EDITOR
            abMode = RevResBootstrap.UseABInEditor;
#endif
            return new Dictionary<string, object>
            {
                ["scene"] = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name,
                ["tutorialLayout"] = TutorialLayout(),
                ["boardControlFrame"] = BoardControlFrame(),
                ["unlockedChapter"] = battle.UnlockedChapter,
                ["chapter"] = battle.Chapter,
                ["round"] = battle.Round,
                ["settleOpen"] = RevUI.IsOpen<RevGame.UI.SettlePanel>(),
                ["rewardOpen"] = RevUI.IsOpen<RevGame.UI.RewardPanel>(),
                ["rewardCards"] = RevUI.Get<RevGame.UI.RewardPanel>()?.CardsForCheck(),
                ["battleBackgroundChapter"] = Object.FindObjectOfType<RevGame.View.GamePresentation>()?.BackgroundChapter ?? 0,
                ["settingsOpen"] = flow.IsAudioSettingsVisible,
                ["campaignStoryReplay"] = progress.ReplayCampaignChapters,
                ["tutorialActive"] = flow.IsTutorialActive,
                ["tutorialOpen"] = RevUI.IsOpen<RevGame.UI.TutorialPanel>(),
                ["scoreIsolated"] = _scoreIsolation != null,
                ["preparationGranted"] = battle.PreparationGranted,
                ["battleElapsed"] = battle.BattleElapsed,
                ["enemyHp"] = TotalHp(battle.EnemyPieces),
                ["playerHp"] = TotalHp(battle.PlayerPieces),
                ["sameBoard"] = lesson != null && ReferenceEquals(lesson.Board, battle.Board),
                ["handCount"] = battle.Hand.Count,
                ["phase"] = battle.Phase.ToString(),
                ["playerCount"] = battle.PlayerPieces.Count,
                ["enemyCount"] = battle.EnemyPieces.Count,
                ["boardHiddenByStory"] = boardHiddenByStory,
                ["boardDepthAttached"] = boardView != null && boardView.BackgroundDepthAttached,
                ["boardHasLiftedSurfaces"] = boardView != null && boardView.HasLiftedSurfaces,
                ["loadedCells"] = boardView == null ? 0 : boardView.CellCount,
                ["loadedPieces"] = boardView == null ? 0 : boardView.PieceCount,
                ["renderedCells"] = boardView == null || boardHiddenByStory ? 0 : boardView.CellCount,
                ["renderedPieces"] = boardView == null || boardHiddenByStory ? 0 : boardView.PieceCount,
                ["prepareOpen"] = RevUI.IsOpen<RevGame.UI.PreparePanel>(),
                ["hudOpen"] = RevUI.IsOpen<RevGame.UI.BattleHudPanel>(),
                ["battleHud"] = RevUI.Get<RevGame.UI.BattleHudPanel>()?.InfoSnapshot(),
                ["guideFrame"] = view == null ? -1 : view.GuideFrame,
                ["guideFrameCount"] = flow.StoryContent?.ExpressionIds.Length ?? 0,
                ["screen"] = flow.Screen.ToString(),
                ["transitioning"] = flow.IsTransitioning,
                ["blocked"] = flow.IsGameplayBlocked,
                ["playing"] = flow.IsStoryPlaying,
                ["storyReady"] = flow.IsStoryReady,
                ["episode"] = flow.StoryId,
                ["line"] = flow.StoryLine,
                ["error"] = flow.LastError,
                ["openingComplete"] = progress.OpeningComplete,
                ["tutorialComplete"] = progress.TutorialComplete,
                ["isolated"] = progress.IsIsolated,
                ["step"] = lesson == null ? "none" : lesson.Step.ToString(),
                ["tutorialAutoStartElapsed"] = lesson?.AutoStartElapsed ?? -1d,
                ["liberties"] = lesson == null ? -1 : lesson.EnemyLiberties,
                ["locked"] = lesson != null && lesson.EnemyLocked
                ,
                ["typing"] = view != null && view.IsTyping,
                ["soundStarted"] = view != null && view.SoundStarted,
                ["visibleCharacters"] = view == null ? 0 : view.VisibleCharacters,
                ["guidePacked"] = view != null && view.GuidePacked,
                ["abMode"] = abMode
            };
        }
        /// <summary>读取场景Renderer与UI边界，验证没有把大厅背景/角色放回HomePanel。</summary>
        /// <summary>在 Play 读取实际 UI 角点和相机投影，验收控件根确实落在棋盘外。</summary>
        private static object BoardControlFrame()
        {
            var hud = RevUI.Get<RevGame.UI.BattleHudPanel>();
            var prepare = RevUI.Get<RevGame.UI.PreparePanel>();
            Camera camera = Camera.main;
            if (hud == null || camera == null || !hud.TryGetComponent(out RevGame.UI.GameMobileLayout frame) || !frame.HasBoardFrame)
            {
                return null;
            }

            var root = (RectTransform)hud.transform;
            const float Tolerance = 1f;
            float edge = RevGame.Core.Consts.BoardSize * RevGame.Core.Consts.CellSize * .5f;
            Vector3 low = camera.WorldToScreenPoint(new Vector3(-edge, -edge, 0f));
            Vector3 high = camera.WorldToScreenPoint(new Vector3(edge, edge, 0f));
            Rect board = Rect.MinMaxRect(low.x + Tolerance, low.y + Tolerance, high.x - Tolerance, high.y - Tolerance);
            Rect safe = RevGame.UI.GameBattleLayout.SafeViewport();
            Rect safePixels = Rect.MinMaxRect(safe.xMin * camera.pixelWidth, safe.yMin * camera.pixelHeight,
                safe.xMax * camera.pixelWidth, safe.yMax * camera.pixelHeight);
            var collisions = new List<string>();
            var outsideSafeArea = new List<string>();
            var corners = new Vector3[4];
            foreach (Transform panel in new[] { hud.transform, prepare == null ? null : prepare.transform })
            {
                if (panel == null || !panel.gameObject.activeInHierarchy)
                {
                    continue;
                }
                // 选中棋子后把可见的移除按钮也纳入棋盘遮挡和安全区检查。
                foreach (string name in new[] { "cards", "infoPlate", "scoreFrame", "btnHome", "btnSettings", "btnReady", "btnRefresh", "btnEye", "btnSkip", "btnRemovePiece" })
                {
                    if (!(panel.Find(name) is RectTransform control) || !control.gameObject.activeInHierarchy)
                    {
                        continue;
                    }
                    control.GetWorldCorners(corners);
                    Vector2 a = RectTransformUtility.WorldToScreenPoint(null, corners[0]);
                    Vector2 b = RectTransformUtility.WorldToScreenPoint(null, corners[2]);
                    Rect bounds = Rect.MinMaxRect(a.x, a.y, b.x, b.y);
                    if (board.Overlaps(bounds))
                    {
                        collisions.Add(name);
                    }
                    if (bounds.xMin < safePixels.xMin - Tolerance || bounds.xMax > safePixels.xMax + Tolerance ||
                        bounds.yMin < safePixels.yMin - Tolerance || bounds.yMax > safePixels.yMax + Tolerance)
                    {
                        outsideSafeArea.Add(name);
                    }
                }
            }
            return new Dictionary<string, object>
            {
                ["designWidth"] = root.rect.width,
                ["designHeight"] = root.rect.height,
                ["fullCamera"] = camera.rect == new Rect(0f, 0f, 1f, 1f),
                ["controlOverlaps"] = collisions.ToArray(),
                ["outsideSafeArea"] = outsideSafeArea.ToArray(),
                ["deviceWidth"] = UnityEngine.Device.Screen.width,
                ["deviceHeight"] = UnityEngine.Device.Screen.height,
                ["mobilePreview"] = UnityEngine.Device.Application.isMobilePlatform,
                ["deviceModel"] = UnityEngine.Device.SystemInfo.deviceModel,
                ["sidebarOffset"] = RevGame.UI.GameBattleLayout.SidebarOffsets(safe,
                    RevGame.UI.GameBattleLayout.BoardViewport(new Vector2(camera.pixelWidth, camera.pixelHeight)))
            };
        }

        /// <summary>核对实际渲染尺寸与可见过场、围棋菜单的采样设置。隐藏的页面不计入回执。</summary>
        private static object BackgroundQualityState()
        {
            var cover = RevUI.Get<RevGame.UI.LoadingPanel>();
            Material material = VisibleRainbow(cover);
            var menus = new Dictionary<string, object>();
            foreach (RevUIPanel panel in new RevUIPanel[]
            {
                RevUI.Get<PvpEntryPanel>(), RevUI.Get<PvpServerPanel>(), RevUI.Get<PvpLanPanel>(), RevUI.Get<PvpAgentSettingsPanel>()
            })
            {
                Material backdrop = VisibleRainbow(panel);
                if (backdrop != null)
                {
                    menus[panel.GetType().Name] = new Dictionary<string, object>
                    {
                        ["material"] = backdrop.name,
                        ["shader"] = backdrop.shader.name,
                        ["pixelFilter"] = backdrop.HasProperty("_PixelFilter") ? (float?)backdrop.GetFloat("_PixelFilter") : null
                    };
                }
            }
            return new Dictionary<string, object>
            {
                ["width"] = Screen.width,
                ["height"] = Screen.height,
                ["coverVisible"] = cover != null && cover.gameObject.activeInHierarchy,
                ["rainbowMaterial"] = material == null ? "" : material.name,
                ["pixelFilter"] = material == null || !material.HasProperty("_PixelFilter") ? null : (float?)material.GetFloat("_PixelFilter"),
                ["pvpMenus"] = menus,
                ["lobby"] = Object.FindObjectOfType<RevGame.View.LobbySceneView>()?.Snapshot()
            };
        }

        /// <summary>只读取当前可见的全屏背景，跳过关闭、回池或切换到传送门原画的面板。</summary>
        private static Material VisibleRainbow(RevUIPanel panel)
        {
            var image = panel == null ? null : panel.transform.Find("screenBackground")?.GetComponent<UnityEngine.UI.Image>();
            return image != null && image.isActiveAndEnabled ? image.material : null;
        }

        /// <summary>核对实际大厅场景、UI 标题字形、控件和场景立绘的落屏边界。</summary>
        private static object LobbySnapshot()
        {
            var lobby = Object.FindObjectOfType<RevGame.View.LobbySceneView>();
            var home = RevUI.Get<RevGame.UI.HomePanel>();
            return new Dictionary<string, object>
            {
                ["lobby"] = lobby?.Snapshot(),
                ["contentLayout"] = home == null ? null : RevGame.UI.GameLobbyLayout.Inspect(home.transform, lobby),
                ["noUIBackdrop"] = home != null && home.transform.Find("screenBackground") == null && home.transform.Find("LobbyBackground") == null,
                ["noUICharacter"] = home != null && home.transform.Find("Yaya") == null
            };
        }
    }
}
#endif
