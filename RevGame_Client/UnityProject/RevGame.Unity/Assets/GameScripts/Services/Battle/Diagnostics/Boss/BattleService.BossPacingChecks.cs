// Boss 循环回归通过真实战斗服务与状态机推进模拟时钟。固定高生命棋局用来隔离顺序和冷却。
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REVGAME_OFFLINE_TESTS
using System;
using System.Collections.Generic;
using RevGame.Battle;
using RevGame.Board;
using RevGame.Core;
using RevGame.Data;
using RevGame.Pieces;
using Revolution;

namespace RevGame.Services
{
    /// <summary>用隔离棋局验收 Boss 的顺序和调度边界。</summary>
    public sealed partial class BattleService
    {
        /// <summary>验证六章完整两圈与第三圈首招。断言失败时调用方抛错，事件和状态机仍会复位。</summary>
        public static string VerifyBossPacingRules(Action<bool, string> check)
        {
            var summaries = new List<string>(Consts.ChapterCount);
            for (int chapter = 1; chapter <= Consts.ChapterCount; chapter++)
            {
                var battle = new BattleService(false, 1029);
                object eventOwner = new object();
                try
                {
                    check(battle.StartRound(chapter, Balance.BossRoundIndex), "节奏夹具建立章节" + chapter);
                    check(battle.LoadBossSkillPreview(chapter), "节奏夹具预警与合法目标" + chapter);
                    Piece boss = battle._enemyPieces[0];
                    IReadOnlyList<BossSkillKind> rotation = BossSkillCatalog.RotationFor(chapter);
                    check(rotation.Count == 10 && new HashSet<BossSkillKind>(rotation).Count == 10, "本章列表恰有十个不同技能");
                    VerifyBossChooseRotation(battle, boss, chapter, rotation, check);

                    battle.Phase = GamePhase.Battle;
                    var owner = new BossOwner(battle, boss);
                    var starts = new List<BossSkillKind>(rotation.Count * 2 + 1);
                    var startedAt = new Dictionary<BossSkillKind, float>();
                    int enrageStarts = 0;
                    int cooldownChecks = 0;
                    RevEvent.AddEventListener<BossSkillInfo>(Events.BossSkillTelegraph, info =>
                    {
                        // 狂暴由血线触发。单独记录，确保下一个列表项与插入之前一致。
                        if (info.Kind == BossSkillKind.Enrage)
                        {
                            enrageStarts++;
                            return;
                        }
                        check(info.Kind == rotation[starts.Count % rotation.Count],
                            "第" + chapter + "章第" + (starts.Count + 1) + "招顺序：" + info.Kind);
                        starts.Add(info.Kind);
                        if (startedAt.TryGetValue(info.Kind, out float previous))
                        {
                            float minimum = BossSkillCatalog.CooldownFor(info.Kind, chapter, owner.Enraged);
                            check(battle._battleElapsed - previous >= minimum, "重复" + info.Kind + "遵守独立冷却");
                            cooldownChecks++;
                        }
                        startedAt[info.Kind] = battle._battleElapsed;
                    }, owner: eventOwner);

                    using (var ai = new BossAI(owner))
                    {
                        // 中途降到狂暴线，仍沿真实 Idle 状态接入狂暴。300 秒是测试的失败上界。
                        bool enteredEnrageRange = false;
                        int target = rotation.Count * 2 + 1;
                        while (battle._battleElapsed < 300f && starts.Count < target)
                        {
                            if (!enteredEnrageRange && starts.Count >= 5 && !boss.BossInvulnerable)
                            {
                                // 冰封蓄力的无敌必须真实结束，避免夹具把被拒的扣血当成跨过血线。
                                boss.TakeDamage(boss.Hp - Math.Max(1, (int)(boss.MaxHp * Balance.BossEnrageHpRatio * .5f)));
                                enteredEnrageRange = boss.HpRatio <= Balance.BossEnrageHpRatio;
                            }
                            battle._battleElapsed += Balance.BattleSimulationStepSeconds;
                            battle.TickBossEffects();
                            ai.Tick(Balance.BattleSimulationStepSeconds);
                        }
                        check(starts.Count == target && cooldownChecks == target - rotation.Count, "完整两圈、回到第一招并核对重复冷却");
                        check(enrageStarts == 1 && owner.Enraged, "第" + chapter + "章狂暴只插入一次，实际=" + enrageStarts);
                        check(owner.NextSkillIndex == 0, "第三圈首招仍在释放，收招前顺位保持");
                        summaries.Add("ch=" + chapter + ",starts=" + starts.Count + ",enrage=" + enrageStarts + ",rotation=" + string.Join(",", rotation));
                    }
                }
                finally
                {
                    RevEvent.RemoveAllByOwner(eventOwner);
                    battle.StopEnemyAI();
                }
            }
            return string.Join("\n", summaries);
        }

        /// <summary>只查询选招，检查冷却占位、末项边界和无目标时的空放。棋局和主将状态保持原值。</summary>
        private static void VerifyBossChooseRotation(BattleService battle, Piece boss, int chapter, IReadOnlyList<BossSkillKind> rotation, Action<bool, string> check)
        {
            var ready = new float[Enum.GetValues(typeof(BossSkillKind)).Length];
            int hp = boss.Hp;
            for (int index = 0; index < rotation.Count; index++)
            {
                check(BossTactics.TryChoose(battle._board, boss, chapter, battle.EnemyIntelligence, ready, 0f, index, out BossSkillPlan plan)
                    && plan.Kind == rotation[index] && plan.IsRotationCast, "当前章只选当前列表项：" + rotation[index]);
            }

            ready[(int)rotation[0]] = 2f;
            check(!BossTactics.TryChoose(battle._board, boss, chapter, battle.EnemyIntelligence, ready, 0f, 0, out _),
                "队首冷却中时等待");
            check(BossTactics.TryChoose(battle._board, boss, chapter, battle.EnemyIntelligence, ready, 2f, 0, out BossSkillPlan resumed)
                && resumed.Kind == rotation[0], "冷却结束仍释放原招");
            check(!BossTactics.TryChoose(battle._board, boss, chapter, battle.EnemyIntelligence, ready, 2f, rotation.Count, out _),
                "拒绝超出章节列表的顺位");

            if (chapter == 1)
            {
                // 另开空棋盘，横扫拿不到敌方目标。状态机收到的计划仍是横扫且带空放标记。
                var emptyBoard = new BoardModel(battle._board.Size);
                check(BossTactics.TryChoose(emptyBoard, boss, chapter, battle.EnemyIntelligence, ready, 2f, 0, out BossSkillPlan empty)
                    && empty.Kind == rotation[0] && empty.EmptyCast, "无目标时按原顺位空放");
            }
            check(boss.Hp == hp, "计划查询不写主将生命");
        }
    }
}
#endif
