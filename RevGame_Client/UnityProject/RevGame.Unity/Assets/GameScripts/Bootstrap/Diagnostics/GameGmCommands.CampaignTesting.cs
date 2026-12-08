#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Collections.Generic;
using RevGame.Automation;
using RevGame.Battle;
using RevGame.Core;
using RevGame.Data;
using RevGame.Flow;
using RevGame.Pieces;
using RevGame.Services;
using RevGame.UI;
using RevGame.View;
using Revolution;
using UnityEngine;

namespace RevGame.Bootstrap
{
    /// <summary>远征开发命令复用正式流程，供人工和 RevMCP 从相同的业务状态验证章回和落子。</summary>
    public static partial class GameGmCommands
    {
        /// <summary>测试类型从图鉴枚举取得，命令目录和中文名解析使用同一组键。</summary>
        private static readonly PieceKind[] TestPieceKinds = (PieceKind[])Enum.GetValues(typeof(PieceKind));

        /// <summary>开发版共用 GM，定向操作只在明确的测试入口中发生，合法落子复用 BattleService。</summary>
        private static void RegisterCampaignTestingCommands()
        {
            RegisterCommand("RevGame/跳转章回", "隔离测试直达指定章和回合的真实准备阶段；accepted 后查章回就绪", args =>
            {
                RequireIsolatedCampaignTest();
                int chapter = args.Int(0), round = args.Int(1);
                ValidateTestRound(chapter, round);
                var flow = RevServices.GetRequired<GameFlow>();
                if (!flow.EnterChapterRoundForDevelopment(chapter, round))
                {
                    throw new RevGMUsageException(flow.LastError);
                }
                return "accepted";
            }, RevGMArg.Int("章节"), RevGMArg.Int("回合"));
            RegisterCommand("RevGame/章回就绪", "只读目标章回的 loading、ready、not-target 或当前阶段", args =>
                (string)CampaignRoundReadiness(args.Int(0), args.Int(1))["status"], RevGMArg.Int("章节"), RevGMArg.Int("回合"));
            RegisterCommand("RevGame/章回目录", "只读章节、回合数、Boss 回合以及所有棋子类型的测试参数", _ =>
            {
                var types = new List<string>(TestPieceKinds.Length);
                foreach (PieceKind kind in TestPieceKinds)
                {
                    types.Add((int)kind + "/" + kind + "/" + PieceCatalog.Get(kind, StarTier.One).DisplayName);
                }
                return "章节=1～" + Consts.ChapterCount + "，回合=1～" + Balance.RoundsPerChapter
                    + "，Boss回合=" + Balance.BossRoundIndex + "，棋子类型=" + string.Join("、", types);
            });
            RegisterCommand("RevGame/固定测试种子", "在隔离大厅设置本次运行的随机种子，复现同输入时的抽牌和敌阵", args =>
            {
                RevServices.GetRequired<GameFlow>().SetBalanceTestSeed(args.Int(0));
                return "seed=" + args.Int(0);
            }, RevGMArg.Int("种子"));
            RegisterCommand("RevGame/六弓箭手开战", "在隔离远征准备阶段用满额六张手牌布置六个弓箭手，并从正式入口开战",
                _ => StartSixArcherTestBattle());
            RegisterCommand("RevGame/Boss布置20弓箭手", "直达任一章的隔离 Boss 准备回合后，空盘布置二十枚一星弓箭手并等待开战", _ =>
            {
                RequireIsolatedCampaignTest();
                var battle = (BattleService)RequireCampaignPreparation();
                BattleResult(battle.DeployBossTestArchers());
                return "deployed=20,kind=Archer,star=1,phase=Prepare";
            });
            RegisterCommand("RevGame/指定手牌", "隔离准备阶段把指定牌编号换成目标棋种和星级；产生新编号，不补额度", args =>
            {
                RequireIsolatedCampaignTest();
                var battle = (BattleService)RequireCampaignPreparation();
                var card = battle.ReplaceTestHandCard(args.Int(0), ParseTestPieceKind(args.Str(1)), ParseTestStar(args.Int(2, 1)));
                if (card == null)
                {
                    throw new RevGMUsageException(battle.LastError);
                }
                return "cardId=" + card.Id + ",kind=" + card.Kind + ",star=" + (int)card.Star;
            }, RevGMArg.Int("牌编号"), RevGMArg.Str("棋子类型"), RevGMArg.Int("星级", 1));
            RegisterCommand("RevGame/落指定棋子", "从真实手牌按类型和可选星级消费一张。星级0取第一张同类牌，落点走正常规则", args =>
            {
                IBattleService battle = RequireCampaignPreparation();
                PieceKind kind = ParseTestPieceKind(args.Str(0));
                int star = args.Int(3, 0);
                if (star != 0)
                {
                    ParseTestStar(star);
                }
                var pos = new BoardPos(args.Int(1), args.Int(2));
                foreach (HandCard card in battle.Hand)
                {
                    if (card.Kind == kind && (star == 0 || (int)card.Star == star))
                    {
                        // 保存不可变牌引用。正常提交后手牌列表会变，必须直接返回。
                        if (!battle.TryPlayCard(card.Id, pos))
                        {
                            throw new RevGMUsageException(battle.LastError);
                        }
                        return "placed=" + card.Kind + ",cardId=" + card.Id + ",star=" + (int)card.Star + ",pos=" + pos;
                    }
                }
                throw new RevGMUsageException("手里没有该种类和星级的牌；隔离测试可先用指定手牌");
            }, RevGMArg.Str("棋子类型"), RevGMArg.Int("X"), RevGMArg.Int("Y"), RevGMArg.Int("星级，0为任意", 0));
            RegisterCommand("RevGame/战术建议", "按准备阶段真实手牌返回建议牌编号与落点，不操作棋盘", args =>
            {
                IBattleService battle = RequireCampaignPreparation();
                int strategy = TestStrategy(args.Str(0, "balanced"));
                return battle.CardsRemaining > 0 && GameBalanceTactics.ChoosePlacement(battle, false, out int cardId,
                    out BoardPos pos, out string reason, strategy)
                    ? "card=" + cardId + ",pos=" + pos + ",reason=" + reason
                    : "none";
            }, RevGMArg.Str("策略", "balanced"));
        }

        /// <summary>仅测试夹具需此门禁，避免改到玩家当前正在使用的持久存档。</summary>
        private static void RequireIsolatedCampaignTest()
        {
            if (!RevServices.GetRequired<StoryProgress>().IsIsolated)
            {
                throw new RevGMUsageException("此测试操作需要隔离存档");
            }
        }

        /// <summary>校验当前导表里确实含被请求的章回。失败时不会提交场景切换。</summary>
        private static void ValidateTestRound(int chapter, int round)
        {
            if (LevelCatalog.GetRound(chapter, round) == null)
            {
                throw new RevGMUsageException("目标章回不存在；可先查章回目录");
            }
        }

        /// <summary>给 GM 和 RevMCP 同一个就绪答案。跨场、剧情、计时、棋盘和 Boss 资源都对应目标才允许操作。</summary>
        internal static Dictionary<string, object> CampaignRoundReadiness(int chapter, int round)
        {
            ValidateTestRound(chapter, round);
            var flow = RevServices.GetRequired<GameFlow>();
            var battle = RevServices.GetRequired<IBattleService>();
            string status = "not-target";
            if (flow.IsTransitioning || flow.IsBossDevelopmentEntering)
            {
                status = "loading";
            }
            else if (flow.Screen == GameScreen.Battle && battle.Chapter == chapter && battle.Round == round)
            {
                status = battle.Phase == GamePhase.Prepare && !IsCampaignPreparationReady(flow, battle) ? "loading"
                    : battle.Phase == GamePhase.Prepare ? "ready" : battle.Phase.ToString();
            }
            return new Dictionary<string, object>
            {
                ["status"] = status, ["ready"] = status == "ready", ["error"] = flow.LastError,
                ["chapter"] = battle.Chapter, ["round"] = battle.Round, ["boss"] = battle.IsBossRound
            };
        }

        /// <summary>只有真实 Prepare 面板、棋盘、反应权限以及 Boss 资源都完成，准备动作才可以执行。</summary>
        private static bool IsCampaignPreparationReady(GameFlow flow, IBattleService battle)
        {
            if (flow.Screen != GameScreen.Battle || flow.IsGameplayBlocked || flow.IsTutorialActive
                || battle.Phase != GamePhase.Prepare || !battle.PreparationGranted || !RevUI.IsOpen<PreparePanel>())
            {
                return false;
            }
            BoardView board = UnityEngine.Object.FindObjectOfType<BoardView>();
            return board != null && board.IsReady && (!battle.IsBossRound || board.AreBossViewsReady(battle.Chapter));
        }

        /// <summary>返回当前可操作的准备局，加载、教学或交火期间明确拒绝。</summary>
        private static IBattleService RequireCampaignPreparation()
        {
            var battle = RequireBattle();
            if (!IsCampaignPreparationReady(RevServices.GetRequired<GameFlow>(), battle))
            {
                throw new RevGMUsageException("请等待目标章回准备阶段就绪");
            }
            return battle;
        }

        /// <summary>先核对隔离存档、准备面板和开战入口，随后部署固定阵容并走玩家的开战流程。</summary>
        private static string StartSixArcherTestBattle()
        {
            RequireIsolatedCampaignTest();
            var battle = (BattleService)RequireCampaignPreparation();
            BattleLogic logic = Logic();
            BattleResult(battle.DeploySixArchersForDevelopment());
            BattleResult(logic.BeginBattle());
            return "deployed=6,phase=Battle";
        }

        /// <summary>接受导表中文名、枚举键或数字。无法识别的值显式报错，避免默认落成剑士。</summary>
        private static PieceKind ParseTestPieceKind(string value)
        {
            if (Enum.TryParse(value, true, out PieceKind kind) && Enum.IsDefined(typeof(PieceKind), kind))
            {
                return kind;
            }
            foreach (PieceKind candidate in TestPieceKinds)
            {
                if (PieceCatalog.Get(candidate, StarTier.One).DisplayName == value)
                {
                    return candidate;
                }
            }
            throw new RevGMUsageException("未知棋子类型；可先查章回目录");
        }

        /// <summary>星级来自真实图鉴的枚举。校验应发生在任何扣牌或替换之前。</summary>
        private static StarTier ParseTestStar(int star)
        {
            if (star < (int)StarTier.One || star > (int)StarTier.Three)
            {
                throw new RevGMUsageException("星级只允许 1～3");
            }
            return (StarTier)star;
        }

        /// <summary>把自动布阵偏好转为现有决策器的参数，拼写无效时拒绝。</summary>
        private static int TestStrategy(string value)
        {
            return value switch
            {
                "balanced" => 0,
                "ranged" => 1,
                "frontline" => -1,
                _ => throw new RevGMUsageException("可选策略为 balanced、ranged 或 frontline")
            };
        }

        /// <summary>按当前战局返回结构化实际手牌和棋子。只响应查询，不改选择或盘面。</summary>
        internal static object CampaignBoardState()
        {
            var battle = RequireBattle();
            var hand = new List<object>(battle.Hand.Count);
            foreach (HandCard card in battle.Hand)
            {
                hand.Add(new Dictionary<string, object>
                {
                    ["id"] = card.Id, ["kind"] = card.Kind.ToString(), ["star"] = (int)card.Star,
                    ["size"] = PieceCatalog.PlayerBodySize(card.Star)
                });
            }
            var pieces = new List<object>(battle.PlayerPieces.Count + battle.EnemyPieces.Count);
            AppendCampaignPieces(pieces, battle.PlayerPieces);
            AppendCampaignPieces(pieces, battle.EnemyPieces);
            // 规则用正无穷表示不限时，JSON 用 null 表达同一状态，保留实际已战斗秒数。
            float duration = battle.BattleDuration;
            return new Dictionary<string, object>
            {
                ["chapter"] = battle.Chapter, ["round"] = battle.Round, ["boss"] = battle.IsBossRound,
                ["phase"] = battle.Phase.ToString(), ["cardsRemaining"] = battle.CardsRemaining,
                ["battleElapsed"] = battle.BattleElapsed, ["battleDuration"] = float.IsPositiveInfinity(duration) ? (float?)null : duration,
                ["hand"] = hand, ["pieces"] = pieces
            };
        }

        /// <summary>返回指定真实牌编号能落的所有格子。全程只查询，同一个编号用后即失效。</summary>
        internal static Dictionary<string, object> CampaignLegalCells(int cardId)
        {
            var battle = (BattleService)RequireCampaignPreparation();
            var cells = new List<object>();
            for (int y = 0; y < Consts.BoardSize; y++)
            {
                for (int x = 0; x < Consts.BoardSize; x++)
                {
                    if (battle.CanPlayTestCardAt(cardId, new BoardPos(x, y)))
                    {
                        cells.Add(new Dictionary<string, object> { ["x"] = x, ["y"] = y });
                    }
                }
            }
            return new Dictionary<string, object> { ["cardId"] = cardId, ["total"] = cells.Count, ["cells"] = cells };
        }

        /// <summary>快照只包含活棋，坐标为棋子的左下角，size 是占用格子边长。</summary>
        private static void AppendCampaignPieces(List<object> result, IReadOnlyList<Piece> pieces)
        {
            foreach (Piece piece in pieces)
            {
                if (piece.IsAlive)
                {
                    result.Add(new Dictionary<string, object>
                    {
                        ["id"] = piece.Id, ["side"] = piece.Side.ToString(), ["kind"] = piece.Def.Kind.ToString(),
                        ["star"] = (int)piece.Def.Star, ["x"] = piece.Pos.X, ["y"] = piece.Pos.Y, ["size"] = piece.Size,
                        ["hp"] = piece.Hp, ["maxHp"] = piece.MaxHp
                    });
                }
            }
        }
    }
}
#endif
