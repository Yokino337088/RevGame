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
                    check(rotation.Count > 0 && new HashSet<BossSkillKind>(rotation).Count == rotation.Count,
                        $"第{chapter}章轮转应有主动技能且无重复，实际={string.Join(",", rotation)}");
                    VerifyBossChooseRotation(battle, boss, chapter, rotation, check);

                    battle.Phase = GamePhase.Battle;
                    var owner = new BossOwner(battle, boss);
                    int target = rotation.Count * 2 + 1;
                    var starts = new List<BossSkillKind>(target);
                    var readyAfterFinish = new Dictionary<BossSkillKind, float>();
                    float nextRotationAt = battle._battleElapsed + Balance.BossFirstSkillSeconds;
                    BossSkillKind? activeSkill = null;
                    int enrageStarts = 0;
                    int cooldownChecks = 0;
                    var telegraphs = new List<BossSkillKind>(1);
                    RevEvent.AddEventListener<BossSkillInfo>(Events.BossSkillTelegraph, info =>
                    {
                        if (info.BossId == boss.Id)
                        {
                            telegraphs.Add(info.Kind);
                        }
                    }, owner: eventOwner);

                    using (var ai = new BossAI(owner))
                    {
                        // 只用配置决定观察窗口。每个预警的顺序与时间仍各自严格检查。
                        float deadline = battle._battleElapsed + BossPacingWindow(rotation, chapter);
                        int enrageHp = Math.Max(1, (int)(boss.MaxHp * Balance.BossEnrageHpRatio * .5f));
                        bool canEnrage = enrageHp / (float)boss.MaxHp <= Balance.BossEnrageHpRatio;
                        bool enteredEnrageRange = false;
                        while (battle._battleElapsed < deadline && starts.Count < target)
                        {
                            if (canEnrage && !enteredEnrageRange && starts.Count >= rotation.Count / 2 && !boss.BossInvulnerable)
                            {
                                // 冰封蓄力的无敌必须真实结束，避免夹具把被拒的扣血当成跨过血线。
                                if (boss.Hp > enrageHp)
                                {
                                    boss.TakeDamage(boss.Hp - enrageHp);
                                }
                                enteredEnrageRange = boss.HpRatio <= Balance.BossEnrageHpRatio;
                            }
                            battle._battleElapsed += Balance.BattleSimulationStepSeconds;
                            battle.TickBossEffects();
                            ai.Tick(Balance.BattleSimulationStepSeconds);
                            // 派发负责收集事件。断言在这一模拟步的外层执行，失败会直接返回具体招式与时间。
                            foreach (BossSkillKind kind in telegraphs)
                            {
                                activeSkill = kind;
                                if (kind == BossSkillKind.Enrage)
                                {
                                    // 狂暴由血线触发，主动轮转仍要保持前一顺位。
                                    enrageStarts++;
                                    continue;
                                }
                                BossSkillKind expected = rotation[starts.Count % rotation.Count];
                                check(kind == expected,
                                    $"第{chapter}章第{starts.Count + 1}招（期望={expected}，实际={kind}，时间={battle._battleElapsed:R}秒）");
                                check(battle._battleElapsed >= nextRotationAt,
                                    $"第{chapter}章 {kind} 应遵守首招等待或公共间隔（最早={nextRotationAt:R}秒，实际={battle._battleElapsed:R}秒）");
                                starts.Add(kind);
                                if (readyAfterFinish.TryGetValue(kind, out float readyAt))
                                {
                                    check(battle._battleElapsed >= readyAt,
                                        $"第{chapter}章 {kind} 应从实际收招时计冷却（最早={readyAt:R}秒，实际={battle._battleElapsed:R}秒）");
                                    cooldownChecks++;
                                }
                            }
                            telegraphs.Clear();
                            if (activeSkill.HasValue && ai.State == BossAIState.Idle)
                            {
                                // 以真实回待机的时刻为锚。冷却乘数取收招时的狂暴状态。
                                BossSkillKind finished = activeSkill.Value;
                                readyAfterFinish[finished] = battle._battleElapsed + BossSkillCatalog.CooldownFor(finished, chapter, owner.Enraged);
                                nextRotationAt = battle._battleElapsed + Balance.BossSkillGapSeconds;
                                activeSkill = null;
                            }
                        }
                        check(starts.Count == target && cooldownChecks == target - rotation.Count,
                            $"第{chapter}章两圈及第三圈首招（期望={target}，实际={starts.Count}，冷却检查={cooldownChecks}，状态={ai.State}，上限={deadline:R}秒）");
                        int expectedEnrage = canEnrage ? 1 : 0;
                        check(enrageStarts == expectedEnrage && owner.Enraged == canEnrage,
                            $"第{chapter}章独立狂暴（配置血线={Balance.BossEnrageHpRatio:R}，期望={expectedEnrage}次，实际={enrageStarts}次）");
                        check(owner.NextSkillIndex == 0, $"第{chapter}章第三圈首招收招前顺位保持为0，实际={owner.NextSkillIndex}");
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

        /// <summary>按两轮完整播放、最长轮转冷却、插入狂暴和固定步取整估算观察上界。</summary>
        private static float BossPacingWindow(IReadOnlyList<BossSkillKind> rotation, int chapter)
        {
            float step = Balance.BattleSimulationStepSeconds;
            float betweenCasts = Balance.BossRecoverSeconds + Balance.BossSkillGapSeconds + step * 2f;
            float round = 0f;
            float longestCooldown = 0f;
            foreach (BossSkillKind kind in rotation)
            {
                BossSkillDef definition = BossSkillCatalog.Get(kind);
                round += definition.Windup + (definition.Count - 1) * definition.Interval + betweenCasts;
                longestCooldown = Math.Max(longestCooldown, BossSkillCatalog.CooldownFor(kind, chapter, false));
                longestCooldown = Math.Max(longestCooldown, BossSkillCatalog.CooldownFor(kind, chapter, true));
            }
            return Balance.BossFirstSkillSeconds + 2f * (round + longestCooldown)
                + BossSkillCatalog.Get(BossSkillKind.Enrage).Windup + betweenCasts + step * 2f;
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
