// 六章Boss手动/AI共用的受控开发GM；只提交真实流程，ready查询完全只读，不通过反复动作轮询造局。
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using RevGame.Core;
using RevGame.Data;
using RevGame.Flow;
using RevGame.Services;
using RevGame.View;
using Revolution;
using UnityEngine;

namespace RevGame.Bootstrap
{
    /// <summary>本部分集中实现游戏 GM 指令中的首领章节相关逻辑，和同名的其他部分一起使用。</summary>
    public static partial class GameGmCommands
    {
        /// <summary>保存首领章节标签的一组值，由诊断用例按索引使用。</summary>
        private static readonly string[] BossChapterLabels = { "第一章", "第二章", "第三章", "第四章", "第五章", "第六章" };

        /// <summary>只读查询同一个章节的准备、施法或入退场取帧窗口。</summary>
        [System.Serializable]
        private sealed class ShowcaseQuery
        {
            /// <summary>要检查的远征章节，一至六。</summary>
            public int chapter = 1;
            /// <summary>零为就绪，一为武器蓄力，二为入场，三为退场，四为代表技能的全屏余波。</summary>
            public int stage = 0;
        }

        /// <summary>GM 与只读 RevMCP 共用同一检查入口，轮询期间只读取实际业务和视图。</summary>
        private static string InspectShowcase(int chapter, int stage)
        {
            ValidateBossChapter(chapter);
            if (stage < 0 || stage > 4)
            {
                throw new RevGMUsageException("演出阶段只允许 0～4");
            }
            GameFlow flow = RevServices.GetRequired<GameFlow>();
            if (stage == 0 && (flow.IsTransitioning || flow.IsBossIntroPlaying || flow.IsBossVictoryPlaying))
            {
                return "waiting";
            }
            BoardView board = Object.FindObjectOfType<BoardView>();
            return board == null ? "waiting" : board.InspectBossShowcase(chapter, stage);
        }

        /// <summary>RegisterAll唯一调用，全部名称归同一注册账本；正式发布不编译这些入口。</summary>
        private static void RegisterBossChapterCommands()
        {
            const string boardFxSchema = "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("game.boss.board-fx", "只读预警和命中格数、网格批次及当前材质版本", boardFxSchema,
                _ => BoardView.ReadBossBoardEffects(), readOnly: true, owner: Registered);
            RegisterCommand("RevGame/Boss棋盘特效状态", "查看实际预警格、命中格、批次和新版材质；返回大厅后应为零", _ =>
            {
                var state = BoardView.ReadBossBoardEffects();
                return string.Join(" ", System.Linq.Enumerable.Select(state, field => field.Key + "=" + field.Value));
            });

            const string portraitSchema = "{\"type\":\"object\",\"properties\":{\"chapter\":{\"type\":\"integer\",\"minimum\":1,\"maximum\":6}},\"required\":[\"chapter\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("game.boss.portrait-frame", "读实际运镜、原画帧与武器表面绑定", portraitSchema,
                json => BoardView.ReadPortraitFrame(JsonUtility.FromJson<ShowcaseQuery>(json).chapter), readOnly: true, owner: Registered);
            RegisterCommand("RevGame/Boss分镜取样", "读取本章入退场的实际位置、景别、横滚、原画帧和表面绑定", args =>
            {
                int chapter = args.Int(0, 1);
                ValidateBossChapter(chapter);
                var shot = BoardView.ReadPortraitFrame(chapter);
                return string.Join(" ", System.Linq.Enumerable.Select(shot, field => field.Key + "=" + field.Value));
            }, RevGMArg.Int("章节", 1));
            const string querySchema = "{\"type\":\"object\",\"properties\":{\"chapter\":{\"type\":\"integer\",\"minimum\":1,\"maximum\":6},\"stage\":{\"type\":\"integer\",\"minimum\":0,\"maximum\":4}},\"required\":[\"chapter\",\"stage\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("game.boss.showcase-state", "只读原画、表面数据、真实演出中段和武器蓄力", querySchema, json =>
            {
                ShowcaseQuery query = JsonUtility.FromJson<ShowcaseQuery>(json);
                return new System.Collections.Generic.Dictionary<string, object> { ["value"] = InspectShowcase(query.chapter, query.stage) };
            }, readOnly: true, owner: Registered);
            RegisterCommand("RevGame/Boss演出核验", "读取当前章节的原画、武器表面、轮换与攻击数值。0核验准备，1等武器蓄力，2等入场，3等退场，4等代表技全屏环境", args =>
            {
                int chapter = args.Int(0);
                int stage = args.Int(1, 0);
                if (args.Count > 2)
                {
                    throw new RevGMUsageException("用法：RevGame/Boss演出核验 章节号 阶段（0～4）");
                }
                return InspectShowcase(chapter, stage);
            }, RevGMArg.Int("章节", 1), RevGMArg.Int("阶段", 0));
            RegisterCommand("RevGame/Boss出场测试", "重播当前活主将出场特写/出生/弹幕/舞动，阶段生命积分不变；accepted后查演出状态", args =>
            {
                if (args.Count != 0)
                {
                    throw new RevGMUsageException("Boss出场测试不需要参数；先进入目标Boss关卡");
                }
                GameFlow flow = RevServices.GetRequired<GameFlow>();

                if (!flow.ReplayBossIntroForDevelopment())
                {
                    throw new RevGMUsageException(flow.LastError);
                }
                return "accepted";
            });
            RegisterCommand("RevGame/Boss退场测试", "预览当前活主将退场特写/死亡/波浪/弹幕，结束还原活棋，不扣血或发奖励", args =>
            {
                if (args.Count != 0)
                {
                    throw new RevGMUsageException("Boss退场测试不需要参数；先进入目标Boss关卡");
                }
                GameFlow flow = RevServices.GetRequired<GameFlow>();

                if (!flow.PreviewBossExitForDevelopment())
                {
                    throw new RevGMUsageException(flow.LastError);
                }
                return "accepted";
            });
            RegisterCommand("RevGame/Boss演出状态", "只读当前出场/退场步骤，运行中等待；completed表示视觉完成，不表示获胜", args =>
            {
                GameFlow flow = RevServices.GetRequired<GameFlow>();
                return "intro=" + flow.BossIntroStage + ",exit=" + flow.BossVictoryStage + ",playing=" + (flow.IsBossIntroPlaying || flow.IsBossVictoryPlaying);
            });
            for (int index = 0; index < BossChapterLabels.Length; index++)
            {
                int chapter = index + 1; // 每次捕获独立局部变量，不能让六条委托都取最后一章。
                RegisterCommand("RevGame/" + BossChapterLabels[index] + "Boss关卡", "直达本章真实Boss准备回合，重开战役、清旧强化；accepted后等待Boss关卡就绪查询", args =>
                {
                    if (args.Count != 0)
                    {
                        throw new RevGMUsageException("本指令不需要参数");
                    }
                    return EnterBossChapter(chapter);
                });
            }
            RegisterCommand("RevGame/进入Boss关卡", "直达章号1～6的真实Boss准备回合，不自动落牌/开战、不写通关存档", args =>
            {
                if (args.Count != 1)
                {
                    throw new RevGMUsageException("用法：RevGame/进入Boss关卡 章节号（1～6）");
                }
                return EnterBossChapter(args.Int(0));
            }, RevGMArg.Int("章节", 1));
            RegisterCommand("RevGame/Boss关卡就绪", "只读目标章节：loading/ready/not-target；加载错误明确失败，ready不表示打赢或已开战", args =>
            {
                if (args.Count != 1)
                {
                    throw new RevGMUsageException("用法：RevGame/Boss关卡就绪 章节号（1～6）");
                }
                int chapter = args.Int(0);
                ValidateBossChapter(chapter);
                GameFlow flow = RevServices.GetRequired<GameFlow>();

                if (flow.IsBossDevelopmentEntering || flow.IsTransitioning || flow.IsBossIntroPlaying)
                {
                    return "loading";
                }
                if (!string.IsNullOrEmpty(flow.LastError))
                {
                    throw new RevGMUsageException(flow.LastError);
                }
                IBattleService battle = RevServices.GetRequired<IBattleService>();

                if (flow.Screen != GameScreen.Battle || RevScene.CurrentName != GameFlow.BattleSceneName
                    || battle.Chapter != chapter || battle.Round != Balance.BossRoundIndex || !battle.IsBossRound)
                {
                    return "not-target";
                }
                BoardView board = Object.FindObjectOfType<BoardView>();

                if (board == null || !board.IsReady || board.BossArtChapter != chapter)
                {
                    return "loading";
                }
                return board.AreBossViewsReady(chapter) ? "ready" : "loading";
            }, RevGMArg.Int("章节", 1));
        }
        /// <summary>
        /// 单次操作直接交付真实 Boss 准备局。原 boss-ai 场景会继续轮询，等过场、入场、增益和棋盘齐备再开战。
        /// 不能把上一章的 Boss 当作新目标，也不能在轮询时反复重载敌阵。
        /// </summary>
        private static string PrepareBossRound(RevGMArgs args)
        {
            if (args.Count > 1)
            {
                throw new RevGMUsageException("用法：RevGame/Boss准备 [章节号]");
            }
            int chapter = args.Int(0, 1);
            ValidateBossChapter(chapter);
            var flow = RevServices.GetRequired<GameFlow>();
            if (flow.IsTransitioning || flow.IsBossDevelopmentEntering)
            {
                return "loading";
            }

            var battle = (BattleService)RevServices.GetRequired<IBattleService>();
            if (args.IsEmpty && flow.Screen == GameScreen.Battle && battle.Chapter > 0)
            {
                chapter = battle.Chapter;
            }
            bool target = flow.Screen == GameScreen.Battle && RevScene.CurrentName == GameFlow.BattleSceneName &&
                battle.Chapter == chapter && battle.Round == Balance.BossRoundIndex && battle.IsBossRound;
            if (!target || (battle.Phase != GamePhase.Prepare && battle.Phase != GamePhase.Battle))
            {
                EnterBossChapter(chapter);
                return "loading";
            }
            if (battle.Phase == GamePhase.Battle)
            {
                return "ready";
            }
            if (!IsCampaignPreparationReady(flow, battle))
            {
                return "loading";
            }
            if (!battle.HasDeployedPlayerPieces)
            {
                // 仅给空盘补验收目标，已有手动阵容原样保留。等真实棋子视图就绪后再开战。
                if (!battle.DeployBossScenarioPlayers())
                {
                    throw new RevGMUsageException(battle.LastError);
                }
                return "loading";
            }
            if (!Logic().BeginBattle())
            {
                throw new RevGMUsageException(battle.LastError);
            }
            return "ready";
        }

        /// <summary>章别按钮、通用直达和旧自动化入口都由战斗域按配置消费目标回合。</summary>
        private static string EnterBossChapter(int chapter)
        {
            ValidateBossChapter(chapter);
            GameFlow flow = RevServices.GetRequired<GameFlow>();

            if (!flow.EnterBossChapterForDevelopment(chapter))
            {
                throw new RevGMUsageException(flow.LastError);
            }
            return "accepted";
        }
        /// <summary>校验首领章节，将不符合规则的情况汇报给调用方。</summary>
        private static void ValidateBossChapter(int chapter)
        {
            if (chapter < 1 || chapter > Consts.ChapterCount)
            {
                throw new RevGMUsageException("Boss章节只允许1～" + Consts.ChapterCount);
            }
        }
    }
}
#endif
