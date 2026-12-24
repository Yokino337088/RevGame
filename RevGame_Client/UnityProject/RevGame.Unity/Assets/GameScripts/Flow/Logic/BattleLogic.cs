// ============================================================
// BattleLogic.cs —— 战斗的节拍器与操作入口，用途见下面类上的注释。
// 每次使用时取得服务，不缓存可能随域退出而失效的实例。
// ============================================================
using System.Text;
using RevGame.Core;
using RevGame.Data;
using RevGame.Pieces;
using RevGame.Services;
using Revolution;

namespace RevGame.Flow
{
    /// <summary>
    /// 战斗的"节拍器 + 总控台"。进战斗屏幕时由流程启动，随战斗域一起销毁，中间一直在跑。
    ///
    /// 它只做两件事：
    /// 一、打拍子。每 0.3125 秒推进一次战斗时间（见 OnStart 里的 Every 和 OnFixedTick），
    ///     攻击、移动、技能都跟着这个节拍往前走。不用每帧算，也不必写成协程。
    /// 二、把门。玩家点按钮、GM 发命令，全部先到这里，由它判断"此刻能不能操作"——
    ///     过场加载中就拒绝，教学步骤没走到也拒绝；只有通过检查才转给战斗服务真正执行。
    ///
    /// 为什么要多这一层：如果界面直接去调战斗服务，过场动画期间的误点、教学步骤之外的乱点，
    /// 都会直接改到棋局数据，事后还查不出是谁点的。集中到这一个入口后，
    /// 判断逻辑只写一遍，调用方看返回值就知道这次操作有没有被拒绝。
    /// 这就是战斗的业务总控门面
    /// </summary>
    [RevLogic(GameDomain.Battle)]
    public sealed partial class BattleLogic : RevLogicBase
    {
#if UNITY_EDITOR
        // 仅Editor诊断计数，涵盖Tick内同步规则和事件回调；不包含后续帧Tween/GPU，也不写Profiler录制。
        // 测量作业独占窗口前清零，退出Play自然释放；正式Player没有此探针与计时开销。
        public static int MeasuredTickCount
        {
            get; private set;
        }
        /// <summary>读取当前实测模拟步总量毫秒，由所属对象在状态变化时更新。</summary>
        public static double MeasuredTickTotalMs
        {
            get; private set;
        }
        /// <summary>读取当前实测模拟步上限毫秒，由所属对象在状态变化时更新。</summary>
        public static double MeasuredTickMaxMs
        {
            get; private set;
        }
        /// <summary>远征分段探针只在隔离的实测窗口开启，记录同一 Unity 帧里的固定步耗时。</summary>
        public static bool CampaignFrameProbeEnabled { get; set; }
        /// <summary>最后几帧的固定步计数和累计毫秒。读回前总会核对帧号。</summary>
        private static readonly CampaignTickFrame[] CampaignFrames = new CampaignTickFrame[8];

        /// <summary>同一帧的 Battle.Tick 计时，包含此方法内部同步发出的业务和表现回调。</summary>
        public struct CampaignTickFrame
        {
            /// <summary>所测 Unity 帧号。</summary>
            public int Frame;
            /// <summary>此帧实际执行的固定步数。</summary>
            public int Count;
            /// <summary>此帧所有固定步的秒表耗时，毫秒。</summary>
            public double Milliseconds;
        }

        /// <summary>只读最近某帧的实测固定步。有探针而此帧无记录表示这一帧没有执行战斗步。</summary>
        public static bool TryReadCampaignTick(int frame, out CampaignTickFrame sample)
        {
            sample = CampaignFrames[frame % CampaignFrames.Length];
            return sample.Count > 0 && sample.Frame == frame;
        }

        /// <summary>从隔离场景重置固定步汇总与帧号缓存，防止前一局污染本局。</summary>
        public static void ResetTickMeasurements()
        {
            MeasuredTickCount = 0;
            MeasuredTickTotalMs = 0;
            MeasuredTickMaxMs = 0;
            System.Array.Clear(CampaignFrames, 0, CampaignFrames.Length);
        }
#endif
        /// <summary>
        /// 战斗服务入口。每次现取而不缓存成字段：域退出会销毁服务，缓存下来就是留着一个失效引用。
        /// 返回接口而不是 BattleService，让视图与自动化只拿到"读状态、发起动作"的窄面，
        /// StopEnemyAI 这类收尾方法不对外暴露。
        /// </summary>
        public IBattleService Battle
        {
            get
            {
                return RevServices.GetRequired<IBattleService>();
            }
        }
        /// <summary>当前章节号，只做转发。快照与日志拼串时用它；界面和自动化各自持有服务，直接读 battle.Chapter。</summary>
        public int Chapter
        {
            get
            {
                return Battle.Chapter;
            }
        }
        /// <summary>当前回合号，0 表示还没开章。OnStart 用 0 判断是否需要开第一章。</summary>
        public int Round
        {
            get
            {
                return Battle.Round;
            }
        }
        /// <summary>在开始回调中更新场景流程相关状态。</summary>
        protected override void OnStart()
        {
            // 驱动也必须按小步到达服务；否则服务虽能细分，画面仍会在 1.25 秒时一次播完两发。
            Every(Balance.BattleSimulationStepSeconds, OnFixedTick);

            if (Battle.Round == 0)
            {
                Battle.BeginCampaign(1);
            }
        }

        /// <summary>由玩法域复核遮挡与服务身份，战斗程序集无需引用流程或界面。</summary>
        private System.Func<bool> _validTactics;
        /// <summary>只保留本域最近一次申报的服务，退出时必须断开。</summary>
        private BattleService _offeredBattle;

        /// <summary>申报后若已暂停、切场或改变输入，当前帧放弃全部旧草稿。</summary>
        private bool CanAdvanceTactics()
        {
            return IsRunning && _offeredBattle != null && _offeredBattle.TacticsStillCurrent() &&
                ReferenceEquals(RevServices.Get<IBattleService>(), _offeredBattle) &&
                RevServices.Get<GameFlow>()?.IsGameplayBlocked == false;
        }

        /// <summary>显示帧只推动私有草稿，固定步仍是唯一的规则提交者。</summary>
        protected override void OnTick(float deltaTime)
        {
            // 清掉旧请求后才能提交开战。战斗帧不扫描磁盘、不查询下载状态。
            if (RevBundleGroups.Enabled && Battle.Phase == GamePhase.Prepare)
            {
                TickChapterDownload();
            }
            if (!RevServices.GetRequired<GameFlow>().IsGameplayBlocked && Battle is BattleService service)
            {
                _offeredBattle = service;
                _validTactics ??= CanAdvanceTactics;
                service.PrepareTactics(UnityEngine.Time.frameCount, _validTactics);
            }
        }

        /// <summary>域退出先停止敌方状态机；基类同时回收本Logic计时器，旧AI不再持有旧棋子。</summary>
        protected override void OnStop()
        {
            BattleService service = RevServices.Get<IBattleService>() as BattleService;
            StopChapterDownload();
            _offeredBattle = null;
            service?.FormationDraft.Cancel();
            service?.StopEnemyAI();
            service?.FlushScore();
        }
        /// <summary>作者原话:这里是固定步长去驱动战斗，锁逻辑帧</summary>
        private void OnFixedTick()
        {
            // 过场遮挡期间不推进准备三秒/战斗时间。SetTickEnabled只管域Tick，不会停Every计时器，
            // 因此必须在这个真实计时入口检查，避免增益提示在玩家看不到时已经播完。
            GameFlow flow = RevServices.Get<GameFlow>();

            if (flow != null && flow.IsGameplayBlocked)
            {
                return;
            }
            // 教学实操时冻结准备随机增益，完成换位后才恢复正常准备计时。
            var lesson = RevLogic.Get<TutorialLogic>();

            //这里直接return就代表不进行tick
            if (flow != null && flow.IsTutorialActive && lesson != null && lesson.Step != TutorialStep.Ready)
            {
                return;
            }
            if (Battle.Phase == GamePhase.Battle || Battle.Phase == GamePhase.Prepare)
            {
#if UNITY_EDITOR
                long started = System.Diagnostics.Stopwatch.GetTimestamp();
                try
                {
#endif
                Battle.Tick(Balance.BattleSimulationStepSeconds);
#if UNITY_EDITOR
                }
                finally
                {
                    double elapsed = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000d / System.Diagnostics.Stopwatch.Frequency;
#if UNITY_EDITOR
                    OpeningTrace.Tick(elapsed);
#endif
                    MeasuredTickCount++;
                    MeasuredTickTotalMs += elapsed;
                    MeasuredTickMaxMs = System.Math.Max(MeasuredTickMaxMs, elapsed);
                    if (CampaignFrameProbeEnabled)
                    {
                        int frame = UnityEngine.Time.frameCount;
                        ref CampaignTickFrame sample = ref CampaignFrames[frame % CampaignFrames.Length];
                        if (sample.Frame != frame)
                        {
                            sample = new CampaignTickFrame { Frame = frame };
                        }
                        sample.Count++;
                        sample.Milliseconds += elapsed;
                    }
                }
#endif
            }
        }

        /// <summary>开战。过场遮挡期间直接拒绝；教学进行中则把这次点击当作"完成教学"，不进入战斗。</summary>
        public bool BeginBattle()
        {
            if (RevServices.GetRequired<GameFlow>().IsGameplayBlocked)
            {
                return false;
            }
            if (RevServices.GetRequired<GameFlow>().IsTutorialActive)
            {
                return RevServices.GetRequired<GameFlow>().CompleteTutorial();
            }
            if (_startAfterDownload)
            {
                return true;
            }
            if (RevBundleGroups.Enabled && RevBundleGroups.Busy)
            {
                // 只接单一次，等框架已停止网络和磁盘工作，再重新检查棋局身份。
                _stopDownload = true;
                _startAfterDownload = true;
                _requestedRound = Battle.Round;
                _requestedChapter = Battle.Chapter;
                return true;
            }
            return Battle.StartBattle();
        }
        /// <summary>刷新手牌。教学期间禁止：教学按预设牌序推进，换一批牌会让后续步骤对不上。</summary>
        public bool RefreshHand()
        {
            return !RevServices.GetRequired<GameFlow>().IsGameplayBlocked && !RevServices.GetRequired<GameFlow>().IsTutorialActive && Battle.RefreshHand();
        }
        /// <summary>选牌。教学期间不禁，由 <see cref="TutorialLogic.AllowCard"/> 判断是不是这一步该选的牌，选成功后推进教学。</summary>
        public bool SelectCard(int id)
        {
            if (RevServices.GetRequired<GameFlow>().IsGameplayBlocked)
            {
                return false;
            }
            var lesson = RevLogic.Get<TutorialLogic>();

            if (lesson != null && !lesson.AllowCard(id))
            {
                return false;
            }
            bool accepted = Battle.SelectCard(id);

            if (accepted)
            {
                lesson?.Observe();
            }
            return accepted;
        }
        /// <summary>出牌落子。教学期间禁止：实操统一走 ClickBoard 的落点引导，不走这条入口，避免两套入口各推一次教学。</summary>
        public bool PlayCard(PieceKind kind, StarTier star, BoardPos pos)
        {
            return !RevServices.GetRequired<GameFlow>().IsGameplayBlocked && !RevServices.GetRequired<GameFlow>().IsTutorialActive && Battle.TryPlayCard(kind, star, pos);
        }
        /// <summary>触屏与GM共用棋盘点击；章间背景加载时和过场一样拒绝输入，不抢跑准备计时。</summary>
        public bool ClickBoard(BoardPos pos)
        {
            if (RevServices.GetRequired<GameFlow>().IsGameplayBlocked)
            {
                return false;
            }
            var lesson = RevLogic.Get<TutorialLogic>();

            if (lesson != null && !lesson.AllowCell(pos))
            {
                return false;
            }
            bool accepted = Battle.HandleBoardClick(pos);

            if (accepted)
            {
                lesson?.Observe();
            }
            return accepted;
        }
        /// <summary>移除与落子使用同一过场/教学门禁，不能借新按钮在Boss入场或教学期间拆掉规则棋。</summary>
        public bool RemovePiece(int id)
        {
            var flow = RevServices.GetRequired<GameFlow>();
            return !flow.IsGameplayBlocked && !flow.IsTutorialActive && Battle.RemovePlayerPiece(id);
        }
        /// <summary>结算后进入下一回合。这一组结算入口都只拦过场遮挡，不额外拦教学。</summary>
        public bool ContinueToNextRound()
        {
            return !RevServices.GetRequired<GameFlow>().IsGameplayBlocked && Battle.ContinueRound();
        }
        /// <summary>交给远征流程安排领奖、转场和对白。返回成功表示已接单，跨帧交接期间不能重复选择。</summary>
        public bool ChooseReward(int index)
        {
            return RevServices.GetRequired<GameFlow>().ChooseCampaignReward(index);
        }
        /// <summary>跳过当前回合；此刻能不能跳过由服务按阶段与回合判断。</summary>
        public bool SkipRound()
        {
            return !RevServices.GetRequired<GameFlow>().IsGameplayBlocked && Battle.SkipRound();
        }
        /// <summary>选择眼石；资格与可用次数由服务校验。</summary>
        public bool SelectEyeStone()
        {
            return !RevServices.GetRequired<GameFlow>().IsGameplayBlocked && Battle.SelectEyeStone();
        }
        /// <summary>快照中的章/回合始终取服务，不提前跳到下一回合，便于对应结算与日志。</summary>
        public string Snapshot()
        {
            var sb = new StringBuilder();
            sb.AppendLine("第 " + Chapter + " 章 · 第 " + Round + " 回合（" + Battle.Phase + "）");
            sb.AppendLine("手牌 " + Battle.Hand.Count + "，剩余额度 " + Battle.CardsRemaining + "，全队攻击加成 " + Battle.TeamAttackBonus);
            sb.AppendLine("轻松模式=" + Battle.VictoryAssistEnabled + "，行动间隔=" + Balance.BattleTickSeconds + "秒，支援事件=" + Battle.BattleEventCount);
            sb.AppendLine("AI=" + Battle.EnemyIntelligence + "档，准备计时=" + Battle.PreparationElapsed + "秒，准备增益已发=" + Battle.PreparationGranted);
            foreach (PreparationBuffDef buff in Battle.PreparationBuffs)
            {
                sb.AppendLine("准备增益：" + buff.Title + "：" + buff.Detail);
            }
            sb.AppendLine("敌阵=" + Battle.EnemyFormation + "，辅助=" + Battle.VictorySupportStatus + "，已战斗=" + Battle.BattleElapsed + "秒");
            foreach (var card in Battle.Hand)
            {
                sb.AppendLine("手牌 #" + card.Id + " " + card.Kind + " " + card.Star);
            }
            foreach (Piece piece in Battle.Board.GetAllPieces())
            {
                sb.AppendLine(piece + " 占格=" + piece.Size + " 气=" + piece.Liberties + " 眼=" + piece.EyeCount + " " + piece.GoState);
            }
            sb.Append(Battle.Board.Dump());
            return sb.ToString();
        }
    }
}
