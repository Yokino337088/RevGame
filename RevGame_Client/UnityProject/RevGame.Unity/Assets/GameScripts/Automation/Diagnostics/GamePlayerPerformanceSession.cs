// 运行时压力夹具复用原BattleService与GameFlow，不使用Editor反射；隔离会话才允许造局。
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Collections.Generic;
using RevGame.Core;
using RevGame.Flow;
using RevGame.Services;
using RevGame.View;
using Revolution;
using UnityEngine;

namespace RevGame.Automation
{
    /// <summary>隔离 Player 的远征复测入口，沿正式流程开局、记录工作量并在返回大厅时回收。</summary>
    public sealed class GamePlayerPerformanceSession : IDisposable
    {
        /// <summary>回传给自动化的采样阶段和失败原因，未开始时处于 idle。</summary>
        private string _stage = "idle", _error = "";
        /// <summary>_version 使旧协程失效，_attacks 用于校验战斗确实产生了出手。</summary>
        private int _version, _attacks;
        /// <summary>服务释放后禁止本轮采样继续推进。</summary>
        private bool _disposed;
        /// <summary>开始采样前的垂直同步设置，用于结束时恢复。</summary>
        private readonly int _originalSync = QualitySettings.vSyncCount;
        /// <summary>开始采样前的帧率限制，用于结束时恢复。</summary>
        private readonly int _originalLimit = Application.targetFrameRate;
        /// <summary>标记本次会话是否采用性能基准测量配置。</summary>
        private readonly bool _benchmark;
        /// <summary>本次普通开局要使用的真实手牌数，零表示沿用密集压力局。</summary>
        private int _normalCards;
        /// <summary>开战前玩家实际拥有的棋子数，供比较自然交火的初始工作量。</summary>
        private int _initialPlayers;
        /// <summary>开战前按本章自然布阵生成的敌人数。压力局也保留实际数。</summary>
        private int _initialEnemies;
        /// <summary>仅由隔离停绘对照借用的背景节点。退出、失败或恢复可见时归还。</summary>
        private SpriteRenderer _diagnosticBackground;
        /// <summary>被测试切换过动效路径的场景。只恢复本次测试借用的实例。</summary>
        private GamePresentation _diagnosticBackgroundPath;
        /// <summary>当前停绘对照所用棋盘，用于识别重复命令和换场。</summary>
        private BoardView _diagnosticBoard;
        /// <summary>被本次隔离对照切回旧遮挡方式的棋盘，退出前归还当章默认模式。</summary>
        private BoardView _diagnosticOcclusionBoard;
        /// <summary>本次实际设为强制停绘的格面。原来关闭的格面不进入清理名单。</summary>
        private readonly List<SpriteRenderer> _suppressedBoardSurfaces = new List<SpriteRenderer>();

        /// <summary>采样负载申请角色等资源时使用的所有者，清理可统一释放。</summary>
        private readonly object _loadOwner = new object();

        /// <summary>已接单的 48/81 棋夹具在入场前申请固定显示预算。普通手牌或手动开局不占用它。</summary>
        internal bool UsesFixedChapterBudget => _normalCards == 0 && (_stage == "loading" || _stage == "ready");

        /// <summary>登记隔离测试入口。旧压力参数保持不变，普通开局另外接收章节与手牌数。</summary>
        public GamePlayerPerformanceSession()
        {
            // 仅显式隔离基准启动解除同步等待，报告必须与默认VSync运行区分。
            _benchmark = RevServices.GetRequired<StoryProgress>().IsIsolated && Array.IndexOf(Environment.GetCommandLineArgs(), "-revBenchmark") >= 0;
            if (_benchmark)
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
            }
            const string empty = "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}";
            const string options = "{\"type\":\"object\",\"properties\":{\"chapter\":{\"type\":\"integer\",\"minimum\":1,\"maximum\":6},\"pieces\":{\"type\":\"integer\",\"enum\":[48,81]}},\"required\":[\"chapter\",\"pieces\"],\"additionalProperties\":false}";
            const string normal = "{\"type\":\"object\",\"properties\":{\"chapter\":{\"type\":\"integer\",\"minimum\":1,\"maximum\":6},\"cards\":{\"type\":\"integer\",\"minimum\":1,\"maximum\":6}},\"required\":[\"chapter\",\"cards\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("game.performance.prepare", "隔离会话固定48/81棋持续负载；仅接受后需等state.ready", options, json =>
            {
                Options p = JsonUtility.FromJson<Options>(json);
                return StartPreparation(p.chapter, p.pieces, 0);
            }, owner: this);
            RevRuntimeAutomation.Register("game.performance.prepare-normal", "使用真实手牌和章节敌阵按正常策略开局；安卓沿正式显示预算",
                normal, json =>
            {
                NormalOptions p = JsonUtility.FromJson<NormalOptions>(json);
                return StartPreparation(p.chapter, 0, p.cards);
            }, owner: this);
            RevRuntimeAutomation.Register("game.performance.state", "只读夹具就绪、实际棋数/攻击、首页回收", empty, _ => State(), true, owner: this);
#if UNITY_EDITOR
            // 纯内存棋盘，与当前战局隔离，只把职业规则断言和局部对照回传。
            RevRuntimeAutomation.Register("game.performance.class-cache-check", "独立48棋核对职业统计失效和稳定查询耗时",
                empty, _ => BattleService.CheckClassRosterCache(), owner: this);
            RevRuntimeAutomation.Register("game.performance.attack-presence-check", "独立棋盘对照射界名单和存在判断的规则及耗时",
                empty, _ => BattleService.CheckAttackPresence(), owner: this);
#endif
            RevRuntimeAutomation.Register("game.performance.background", "只读当前章节背景的实际纹理、图集和显示状态", empty,
                _ => BackgroundState(FindBackground()), true, owner: this);
            const string visibility = "{\"type\":\"object\",\"properties\":{\"visible\":{\"type\":\"boolean\"}},\"required\":[\"visible\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("game.performance.background-visibility", "仅隔离交火对照停绘背景；退场还原",
                visibility, json => SetBackgroundVisibility(JsonUtility.FromJson<RenderVisibility>(json).visible), owner: this);
            const string swampFlow = "{\"type\":\"object\",\"properties\":{\"vertex\":{\"type\":\"boolean\"},\"previewSeconds\":{\"type\":\"number\",\"minimum\":-1}},\"required\":[\"vertex\",\"previewSeconds\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("game.performance.background-flow", "隔离第四章对照顶点/片元水流。预览秒数为 -1 时照常播放",
                swampFlow, json =>
                {
                    SwampFlowOptions p = JsonUtility.FromJson<SwampFlowOptions>(json);
                    return SetSwampFlow(p.vertex, p.previewSeconds);
                }, owner: this);
            const string backgroundBake = "{\"type\":\"object\",\"properties\":{\"enabled\":{\"type\":\"boolean\"},\"previewSeconds\":{\"type\":\"number\",\"minimum\":-1,\"maximum\":600}},\"required\":[\"enabled\",\"previewSeconds\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("game.performance.background-bake", "在隔离交火切换实时/预烘背景。预览秒数 -1 表示继续播放",
                backgroundBake, json =>
                {
                    BackgroundBakeOptions p = JsonUtility.FromJson<BackgroundBakeOptions>(json);
                    return SetBackgroundBake(p.enabled, p.previewSeconds);
                }, owner: this);
            RevRuntimeAutomation.Register("game.performance.board-visibility", "仅隔离交火停绘棋盘格面，保持背景深度、提示和棋子；退场还原",
                visibility, json => SetBoardVisibility(JsonUtility.FromJson<RenderVisibility>(json).visible), owner: this);
            const string occlusion = "{\"type\":\"object\",\"properties\":{\"expanded\":{\"type\":\"boolean\"}},\"required\":[\"expanded\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("game.performance.background-occlusion", "隔离当前章切换棋盘遮挡。true 用默认范围，false 恢复该章旧方式",
                occlusion, json => SetBackgroundOcclusion(JsonUtility.FromJson<BackgroundOcclusionOptions>(json).expanded), owner: this);
            RevRuntimeAutomation.Register("game.performance.swamp-occlusion", "隔离第四章比较旧格芯和扩展遮挡；true 为默认扩展，false 为旧格芯",
                occlusion, json => SetBackgroundOcclusion(JsonUtility.FromJson<BackgroundOcclusionOptions>(json).expanded, swampOnly: true), owner: this);
            RevRuntimeAutomation.Register("game.performance.cleanup", "取消维持负载并经GameFlow返回首页；等待state.cleaned", empty, _ =>
            {
                Cleanup(++_version).Forget();
                return State();
            }, owner: this);
        }

        /// <summary>隔离归因请求。只改变目标渲染层是否提交绘制。</summary>
        [Serializable]
        private sealed class RenderVisibility
        {
            /// <summary>真表示恢复该层，假表示暂时停绘。</summary>
            public bool visible;
        }

        /// <summary>隔离远征的遮挡对照。遮挡使用当前实际图集和章节相机。</summary>
        [Serializable]
        private sealed class BackgroundOcclusionOptions
        {
            /// <summary>真恢复当章默认遮挡，假回到当章旧方式。第一章的旧方式会暂时摘下预通道。</summary>
            public bool expanded;
        }

        /// <summary>隔离的第四章水流选择，允许两张截图使用同一个渲染时间。</summary>
        [Serializable]
        private sealed class SwampFlowOptions
        {
            /// <summary>真使用实际网格的顶点水流，假在每个片元实时计算水流。</summary>
            public bool vertex;
            /// <summary>冻结渲染时钟的秒数。-1 让背景按现有场景时钟播放。</summary>
            public float previewSeconds;
        }

        /// <summary>背景烘焙对照可冻结同一秒，仅改画面，不修改战斗时钟。</summary>
        [Serializable]
        private sealed class BackgroundBakeOptions
        {
            /// <summary>真表示使用图集，假表示使用已经启用的实时优化。</summary>
            public bool enabled;
            /// <summary>非负秒数用于截图。-1 让两条路径继续播放。</summary>
            public float previewSeconds;
        }

        /// <summary>普通复测请求。牌数受真实手牌和本轮额度约束，不直接生成棋子。</summary>
        [Serializable]
        private sealed class NormalOptions
        {
            /// <summary>正式选关入口使用的章节编号。</summary>
            public int chapter;
            /// <summary>准备阶段通过真实选牌落子入口使用的牌数。</summary>
            public int cards;
        }

        /// <summary>远征性能测试夹具接收的章节和落子数量。</summary>
        [Serializable] private sealed class Options
        {
            /// <summary>chapter 指定测试章节，pieces 指定本轮计划放置的棋子数量。</summary>
            public int chapter, pieces;
        }
        /// <summary>只读的隔离复测状态。普通对照同时报告初始棋数、当前阶段和攻击累计值。</summary>
        [Serializable] private sealed class Status
        {
            /// <summary>阶段、错误信息和当前业务画面，供自动化等待目标负载。</summary>
            public string stage, error, screen;
            /// <summary>依次记录负载就绪、隔离、切场、清理、全屏与基准测量状态。</summary>
            public bool ready, isolated, transitioning, cleaned, fullscreen, benchmark;
            /// <summary>实读分辨率和窗口模式，报告用它们说明采样条件。</summary>
            public string resolution, windowMode;
            /// <summary>棋子数、出手数、存活逻辑数和棋子引用数，分别用来核对负载和清理。</summary>
            public int pieces, attacks, logic, pieceRefs;
            /// <summary>是否采用正常手牌与真实交火规则。</summary>
            public bool normal;
            /// <summary>开战前玩家的实际棋数。</summary>
            public int initialPlayers;
            /// <summary>开战前本章实际生成的敌人数。</summary>
            public int initialEnemies;
            /// <summary>模型当前游玩阶段；普通局结算后不能继续当作交火样本。</summary>
            public string phase;
        }

        /// <summary>读取实战和清理状态。棋数与攻击累计均来自生产服务。</summary>
        private Status State()
        {
            GameFlow flow = RevServices.GetRequired<GameFlow>();
            IBattleService battle = RevServices.GetRequired<IBattleService>();
            int refs = RevResManager.GetRefCount("Atlases", "PieceFrames");
            return new Status
            {
                fullscreen = Screen.fullScreen, windowMode = Screen.fullScreenMode.ToString(), resolution = Screen.width + "x" + Screen.height, benchmark = _benchmark,
                stage = _stage, error = _error, screen = flow.Screen.ToString(), ready = _stage == "ready",
                isolated = RevServices.GetRequired<StoryProgress>().IsIsolated, transitioning = flow.IsTransitioning,
                pieces = battle.PlayerPieces.Count + battle.EnemyPieces.Count, attacks = _attacks,
                normal = _normalCards > 0, initialPlayers = _initialPlayers, initialEnemies = _initialEnemies,
                phase = battle.Phase.ToString(),
                logic = RevLogic.Count, pieceRefs = refs,
                cleaned = _stage == "cleaned" && flow.Screen == GameScreen.Home && !flow.IsTransitioning && RevLogic.Count == 0 && refs == 0 && UnityEngine.Object.FindObjectOfType<BoardView>() == null
            };
        }

        /// <summary>隔离场景接单后才设置预算意图，拒绝并发开始。返回状态仍需等待正式入场。</summary>
        private object StartPreparation(int chapter, int pieces, int cards)
        {
            if (!RevServices.GetRequired<StoryProgress>().IsIsolated || _stage == "loading" || _stage == "ready" || _stage == "cleaning")
            {
                throw new InvalidOperationException("需要隔离会话且无活动压力夹具；先cleanup");
            }

            _normalCards = cards;
            _initialPlayers = _initialEnemies = 0;
            _stage = "loading";
            _error = "";
            Prepare(chapter, pieces, cards, ++_version).Forget();
            return State();
        }

        /// <summary>按真实时间等待业务条件，释放、换代或等待超过上限时中止测试。</summary>
        private async RevTask Wait(Func<bool> condition, int version)
        {
            double end = Time.realtimeSinceStartupAsDouble + 60;
            while (!condition())
            {
                if (_disposed || version != _version)
                {
                    throw new OperationCanceledException();
                }
                if (Time.realtimeSinceStartupAsDouble > end)
                {
                    throw new TimeoutException("压力夹具等待正式场景交付超时");
                }
                // 与Editor夹具一致，通过正式剧情入口推进章节对白；不直接修改剧情完成标记。
                GameFlow flow = RevServices.GetRequired<GameFlow>();
                if (flow.IsStoryPlaying && !flow.IsTransitioning)
                {
                    flow.AdvanceStory();
                }
                await RevTask.Yield();
            }
            if (_disposed || version != _version)
            {
                throw new OperationCanceledException();
            }
        }

        /// <summary>走正式选关、资源交接和开战。普通局使用真实手牌，密集夹具才持续补足负载。</summary>
        private async RevTask Prepare(int chapter, int pieces, int cards, int version)
        {
            try
            {
                GameFlow flow = RevServices.GetRequired<GameFlow>();
                // 先等旧场景交割结束，再回到大厅重新进入测试章，避免在上一次对局或过场中布置负载。
                await Wait(() => !flow.IsTransitioning, version);
                if (flow.Screen != GameScreen.Home)
                {
                    flow.ReturnHome();
                }
                await Wait(() => flow.Screen == GameScreen.Home && !flow.IsTransitioning && !flow.IsGameplayBlocked, version);
                var b = (BattleService)RevServices.GetRequired<IBattleService>();
                b.UnlockAllChaptersForDevelopment();
                if (!flow.OpenLevels())
                {
                    throw new InvalidOperationException(flow.LastError);
                }
                // 选关是异步交接。等页面归还控制权再进战斗，否则冷进会被正式入口拒绝。
                await Wait(() => flow.Screen == GameScreen.LevelSelect && !flow.IsTransitioning && !flow.IsGameplayBlocked, version);
                if (!flow.EnterBattle(chapter))
                {
                    throw new InvalidOperationException(flow.LastError);
                }
                await Wait(() => !flow.IsTransitioning && !flow.IsGameplayBlocked && b.Phase == GamePhase.Prepare, version);
#if UNITY_EDITOR
                OpeningTrace.Mark(1);
#endif
                if (cards == 0 && !b.LoadPerformanceScenario(chapter, pieces))
                {
                    throw new InvalidOperationException(b.LastError);
                }
                await Wait(() => b.PreparationGranted && !flow.IsGameplayBlocked && UnityEngine.Object.FindObjectOfType<BoardView>()?.IsReady == true, version);
                BattleLogic logic = RevLogic.Get<BattleLogic>();
                if (cards > 0)
                {
                    if (flow.IsTutorialActive)
                    {
                        throw new InvalidOperationException("普通远征对照需要先完成新手教学");
                    }
                    PlaceNormalCards(b, logic, cards);
                }
                _initialPlayers = b.PlayerPieces.Count;
                _initialEnemies = b.EnemyPieces.Count;
                _attacks = 0;
                RevEvent.AddEventListener<PieceAttackInfo>(Events.PieceAttacked, _ => _attacks++, owner: _loadOwner);
#if UNITY_EDITOR
                // 模拟玩家观察棋盘，默认立即开始。使用相同的退出检查，不能复活被取消的测量。
                int startFrame = Time.frameCount;
                if (OpeningTrace.Hold > 0)
                {
                    await Wait(() => Time.frameCount - startFrame >= OpeningTrace.Hold, version);
                }
                OpeningTrace.Mark(2);
#endif
                if (!logic.BeginBattle())
                {
                    throw new InvalidOperationException(b.LastError);
                }
                if (cards == 0)
                {
                    RevTimer.Every(1f, Sustain, domain: RevTimeDomain.Unscaled, owner: _loadOwner);
                }
                _stage = "ready";
            }
            catch (Exception e)
            {
                if (version == _version)
                {
                    _stage = "failed";
                    _error = e.ToString();
                    ReleaseLoad();
                }
            }
        }

        /// <summary>沿用前排接敌、远程留后排的已登记策略，只提交真实选牌和棋盘点击。</summary>
        private static void PlaceNormalCards(IBattleService battle, BattleLogic logic, int cards)
        {
            for (int index = 0; index < cards; index++)
            {
                if (!GameBalanceTactics.ChoosePlacement(battle, false, out int cardId, out BoardPos cell, out string reason)
                    || !logic.SelectCard(cardId) || !logic.ClickBoard(cell))
                {
                    throw new InvalidOperationException("普通远征布阵未能完成：" + reason + " " + battle.LastError);
                }
            }
        }

        /// <summary>仅供诊断查询当前场景的章节背景，避免在帧循环做对象查找。</summary>
        private static SpriteRenderer FindBackground()
        {
            return UnityEngine.Object.FindObjectOfType<GamePresentation>()?.BackgroundRenderer;
        }

        /// <summary>报告实际纹理与实例动效参数。原画采样参数优先读 Renderer 的覆盖，资源内存用 Unity 对象口径。</summary>
        private static object BackgroundState(SpriteRenderer renderer)
        {
            Sprite sprite = renderer == null ? null : renderer.sprite;
            Texture2D texture = sprite == null ? null : sprite.texture;
            if (texture == null)
            {
                return new Dictionary<string, object> { ["available"] = false };
            }

            Rect artwork = sprite.rect;
            Material material = renderer.sharedMaterial;
            bool supportsVertexFlow = material != null && material.HasProperty(ChapterBackgroundLease.SwampVertexFlowId);
            Texture2D motion = ChapterBackgroundMotionBake.GetAtlas(material);
            var properties = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(properties);
            bool baked = motion != null && properties.GetFloat(ChapterBackgroundMotionBake.EnabledId) > .5f;
            return new Dictionary<string, object>
            {
                ["available"] = true,
                ["visible"] = renderer.enabled,
                ["shader"] = material?.shader.name,
                ["vertices"] = sprite.vertices.Length,
                ["flowDistance"] = ReadBackgroundFloat(material, properties, ChapterBackgroundLease.FlowDistanceId),
                ["iceUnderlay"] = ReadBackgroundFloat(material, properties, ChapterBackgroundLease.IceUnderlayId),
                ["swampVertexFlow"] = !baked && supportsVertexFlow && properties.GetFloat(ChapterBackgroundLease.SwampVertexFlowId) > .5f,
                ["bakeAvailable"] = motion != null,
                ["bakeEnabled"] = baked,
                ["bakeFormat"] = motion == null ? "" : motion.format.ToString(),
                ["bakeWidth"] = motion == null ? 0 : motion.width,
                ["bakeHeight"] = motion == null ? 0 : motion.height,
                ["bakeTextureBytes"] = motion == null ? 0 : UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(motion),
                ["spriteWidth"] = artwork.width,
                ["spriteHeight"] = artwork.height,
                ["textureWidth"] = texture.width,
                ["textureHeight"] = texture.height,
                ["packed"] = sprite.packed,
                ["format"] = texture.format.ToString(),
                ["mipmapCount"] = texture.mipmapCount,
                ["unityTextureBytes"] = UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(texture)
            };
        }

        /// <summary>诊断读取一次实际生效的值。当前材质不支持时返回空，参数块中的零仍是有效覆盖。</summary>
        private static float? ReadBackgroundFloat(Material material, MaterialPropertyBlock properties, int id)
        {
            if (material == null || !material.HasProperty(id))
            {
                return null;
            }
            return properties.HasFloat(id) ? properties.GetFloat(id) : material.GetFloat(id);
        }

        /// <summary>只允许在已就绪的隔离远征交火内变更渲染对照。其他状态直接拒绝。</summary>
        private void RequireRenderIsolation()
        {
            GameFlow flow = RevServices.GetRequired<GameFlow>();
            if (_stage != "ready" || !RevServices.GetRequired<StoryProgress>().IsIsolated
                || flow.Screen != GameScreen.Battle || flow.IsTransitioning
                || RevServices.GetRequired<IBattleService>().Phase != GamePhase.Battle)
            {
                throw new InvalidOperationException("渲染对照需要已就绪的隔离远征交火");
            }
        }

        /// <summary>同一隔离战斗中临时停绘背景。工作量和材质继续由原场景服务持有。</summary>
        private object SetBackgroundVisibility(bool visible)
        {
            // 背景显隐用于隔离渲染成本，开始前确认环境允许，并取得本章实际生效的背景对象。
            RequireRenderIsolation();
            SpriteRenderer renderer = FindBackground();
            if (renderer == null || renderer.sprite == null)
            {
                throw new InvalidOperationException("当前章节的实际背景未就绪");
            }

            if (visible)
            {
                RestoreDiagnosticBackground();
            }
            else if (_diagnosticBackground != renderer)
            {
                RestoreDiagnosticBackground();
                if (!renderer.enabled)
                {
                    throw new InvalidOperationException("背景原本不可见，无法开始停绘对照");
                }

                _diagnosticBackground = renderer;
                renderer.enabled = false;
            }

            return BackgroundState(renderer);
        }

        /// <summary>只恢复由本次诊断停绘的节点。场景已销毁时直接归还引用。</summary>
        private void RestoreDiagnosticBackground()
        {
            if (_diagnosticBackground != null)
            {
                _diagnosticBackground.enabled = true;
            }
            _diagnosticBackground = null;
        }

        /// <summary>切换当前实际背景的水流计算，只对第四章世界 Sprite 生效，并返回真实参数状态。</summary>
        private object SetSwampFlow(bool vertex, float previewSeconds)
        {
            RequireRenderIsolation();
            GamePresentation presentation = UnityEngine.Object.FindObjectOfType<GamePresentation>();
            if (_diagnosticBackgroundPath != presentation)
            {
                RestoreDiagnosticBackgroundPath();
            }
            if (presentation == null || !presentation.TrySetSwampFlowForDiagnostics(vertex, previewSeconds))
            {
                throw new InvalidOperationException("第四章的世界背景水流网格未就绪");
            }
            _diagnosticBackgroundPath = presentation;
            return BackgroundState(presentation.BackgroundRenderer);
        }

        /// <summary>同一隔离交火切换烘焙路径并回读实际纹理和默认画面。缺图或旧包时拒绝。</summary>
        private object SetBackgroundBake(bool enabled, float previewSeconds)
        {
            RequireRenderIsolation();
            GamePresentation presentation = UnityEngine.Object.FindObjectOfType<GamePresentation>();
            if (_diagnosticBackgroundPath != presentation)
            {
                RestoreDiagnosticBackgroundPath();
            }
            if (presentation == null || !presentation.TrySetBackgroundBakeForDiagnostics(enabled, previewSeconds))
            {
                throw new InvalidOperationException("当前章节没有适用的世界背景烘焙图集");
            }
            _diagnosticBackgroundPath = presentation;
            return BackgroundState(presentation.BackgroundRenderer);
        }

        /// <summary>恢复本次借用的渲染器到入场路径和正常时钟。已交接或销毁的场景跳过写入。</summary>
        private void RestoreDiagnosticBackgroundPath()
        {
            if (_diagnosticBackgroundPath != null)
            {
                _diagnosticBackgroundPath.RestoreBackgroundDiagnostics();
            }
            _diagnosticBackgroundPath = null;
        }

        /// <summary>只停绘 SpriteRenderer 格面本身，保留深度预通道与所有其他棋盘渲染，返回实际格数。</summary>
        private object SetBoardVisibility(bool visible)
        {
            RequireRenderIsolation();
            BoardView board = UnityEngine.Object.FindObjectOfType<BoardView>();
            if (board == null || !board.IsReady)
            {
                throw new InvalidOperationException("当前棋盘格面未就绪");
            }
            if (visible || _diagnosticBoard != board)
            {
                RestoreDiagnosticBoard();
            }
            if (!visible && _diagnosticBoard == null)
            {
                _diagnosticBoard = board;
                board.SuppressSurfaceDraws(_suppressedBoardSurfaces);
            }
            return board.SurfaceDrawSnapshot();
        }

        /// <summary>仅恢复本次强制停绘的格面，并清空列表，防止下一章沿用旧对象。</summary>
        private void RestoreDiagnosticBoard()
        {
            foreach (SpriteRenderer surface in _suppressedBoardSurfaces)
            {
                if (surface != null)
                {
                    surface.forceRenderingOff = false;
                }
            }
            _suppressedBoardSurfaces.Clear();
            _diagnosticBoard = null;
        }

        /// <summary>只在隔离交火切换真实遮挡几何，并回读已经挂载的状态。</summary>
        private object SetBackgroundOcclusion(bool expanded, bool swampOnly = false)
        {
            RequireRenderIsolation();
            BoardView board = UnityEngine.Object.FindObjectOfType<BoardView>();
            if (_diagnosticOcclusionBoard != board)
            {
                RestoreDiagnosticOcclusion();
            }
            if (board == null || (swampOnly && board.SurfaceChapter != 4) || !board.TrySetBackgroundOcclusionForDiagnostics(expanded))
            {
                throw new InvalidOperationException("当前静止棋盘的遮挡对照不可用");
            }
            _diagnosticOcclusionBoard = expanded ? null : board;
            return board.SurfaceDrawSnapshot();
        }

        /// <summary>归还本次借用的格芯模式。格面演出或棋盘已退场时，由棋盘原有生命周期回收。</summary>
        private void RestoreDiagnosticOcclusion()
        {
            if (_diagnosticOcclusionBoard != null)
            {
                _diagnosticOcclusionBoard.TrySetBackgroundOcclusionForDiagnostics(true);
                _diagnosticOcclusionBoard = null;
            }
        }

        /// <summary>让战斗服务维持当前性能测试所需的负载。</summary>
        private void Sustain()
        {
            ((BattleService)RevServices.GetRequired<IBattleService>()).SustainPerformanceScenario();
        }

        /// <summary>停止隔离负载与事件监听，并在交割场景前恢复诊断停绘状态。</summary>
        private void ReleaseLoad()
        {
            RestoreDiagnosticBackground();
            RestoreDiagnosticBackgroundPath();
            RestoreDiagnosticBoard();
            RestoreDiagnosticOcclusion();
            RevTimer.CancelAllOf(_loadOwner);
            RevEvent.RemoveAllByOwner(_loadOwner);
        }

        /// <summary>停止本轮负载并回到大厅，核对退出与资源释放后再标记清理完成。</summary>
        private async RevTask Cleanup(int version)
        {
            _stage = "cleaning";
            // 先释放测试持有的负载资源，再等待正常返回大厅；清理状态必须以实际业务现场为准。
            ReleaseLoad();
            try
            {
                GameFlow flow = RevServices.GetRequired<GameFlow>();
                await Wait(() => !flow.IsTransitioning, version);
                if (flow.Screen != GameScreen.Home && !flow.ReturnHome())
                {
                    throw new InvalidOperationException(flow.LastError);
                }
                await Wait(() => flow.Screen == GameScreen.Home && !flow.IsTransitioning, version);
                _stage = "cleaned";
            }
            catch (Exception e)
            {
                if (version == _version)
                {
                    _stage = "failed";
                    _error = e.ToString();
                }
            }
        }

        /// <summary>结束采样、释放负载，并恢复基准测量临时调整过的显示设置。</summary>
        public void Dispose()
        {
            _disposed = true;
            if (_benchmark)
            {
                QualitySettings.vSyncCount = _originalSync;
                Application.targetFrameRate = _originalLimit;
            }
            _version++;
            ReleaseLoad();
            RevRuntimeAutomation.UnregisterAllOf(this);
        }
    }
}
#endif
