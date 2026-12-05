// Boss 状态机离线回归：链接真实 BossAI / BossStates / BossTactics / BattleService，不复制任何算法。
// 覆盖：章节难度、技能三段节奏（预警→命中→收招）、躲避有效、全部技能可执行、瞬移落点、终态与回收。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RevGame.Battle;
using RevGame.Core;
using RevGame.Data;
using RevGame.Pieces;
using RevGame.Services;
using Revolution;

internal static class BossRegression
{
    /// <summary>本文件执行过的断言数，汇总进总报告。</summary>
    private static int _assertions;
    /// <summary>一个模拟小步（与正式战斗相同的固定步长）。</summary>
    private static float Step => Balance.BattleSimulationStepSeconds;

    /// <summary>执行 Boss 离线用例，返回通过的断言数及完成的规则场景数。首条失败会中断调用。</summary>
    public static int Run(string dataDirectory, out int scenarios)
    {
        _assertions = 0;
        scenarios = 0;
        VerifyChapterDifficulty(dataDirectory);
        scenarios++;
        VerifySkillRhythm();
        scenarios++;
        VerifySnipeCanBeDodged();
        scenarios++;
        VerifyEverySkill();
        scenarios++;
        VerifyBulletRingIsGlobal();
        scenarios++;
        // 复用六章轮转验收。队首冷却时应等待，每次收招后才会推进顺位。
        Console.WriteLine(BattleService.VerifyBossPacingRules(Assert));
        scenarios++;
        VerifyEnrageOnce();
        scenarios++;
        VerifyLifecycle();
        scenarios++;
        VerifyBossDurability();
        scenarios++;
        return _assertions;
    }
    /// <summary>厚血必须来自真实出生配置；主将百分比减伤不能蔓延到护卫或吞掉炮火的固定下限。</summary>
    private static void VerifyBossDurability()
    {
        var battle = BattleService.CreateBossRegressionFixture(1);
        try
        {
            Piece boss = battle.AddRegressionBoss(new BoardPos(3, 6), 2);
            Piece guard = battle.AddRegressionPiece(PieceKind.Shield, StarTier.One, GameSide.Enemy, new BoardPos(0, 0), 50f);
            int hp = boss.Hp;
            int predicted = battle.RegressionPercentDamage(boss, .1f, 25, true);
            Assert(boss.Hp == hp, "主将百分比伤害预判不扣血");
            int bossBeforeDefense = Math.Max(25, (int)(boss.MaxHp * (double)Balance.BossPercentDamageScale * .1f));
            int guardBeforeDefense = Math.Max(25, (int)(guard.MaxHp * (double).1f));
            double enemyDefense = Balance.EnemyDefenseMultiplier;
            Assert(predicted == Math.Max(1, (int)(bossBeforeDefense / enemyDefense)), "主将独立百分比系数与敌方统一防御都生效");
            Assert(battle.RegressionPercentDamage(boss, .1f, 25, false) == predicted && hp - boss.Hp == predicted, "主将预测与实际扣血一致");
            Assert(battle.RegressionPercentDamage(guard, .1f, 25, true) == Math.Max(1, (int)(guardBeforeDefense / enemyDefense)), "护卫只吃统一防御，不套用主将百分比减伤");
            Assert(battle.RegressionPercentDamage(boss, .000001f, 25, true) == Math.Max(1, (int)(25 / enemyDefense)),
                "炮火固定下限不乘主将百分比系数，仍经过统一防御");
        }
        finally { battle.StopEnemyAI(); }

        var spawn = new BattleService(false, 20261028);
        try
        {
            Assert(spawn.BeginHelperBalanceFixture(1, Balance.BossRoundIndex), "从真实关卡配置创建主将");
            Piece boss = null;
            foreach (Piece p in spawn.EnemyPieces)
            {
                if (p.IsKing)
                {
                    boss = p;
                    break;
                }
            }
            Assert(boss != null, "Boss回合实际生成主将");
            float expected = LevelCatalog.GetRound(1, Balance.BossRoundIndex).AttackScale * Balance.BossAttackMultiplier;
            Assert(Math.Abs(boss.AttackScale - expected) < .00001f, "主将实例攻击乘入Excel独立倍率");
        }
        finally { spawn.StopEnemyAI(); }
    }
    /// <summary>用导表中的归属和倍率验调度契约，支持有意调平章节难度。</summary>
    private static void VerifyChapterDifficulty(string dataDirectory)
    {
        // 用生成表和生产解析器重新读取行序，期望值与运行时整理后的 RotationFor 各自独立。
        var table = new BossSkillConfigTable();
        table.LoadText(File.ReadAllText(Path.Combine(dataDirectory, table.ResourceName + ".txt")), out int errors);
        Assert(errors == 0, $"Boss 导表的原始轮转数据必须可完整解析（错误行={errors}）");
        for (int chapter = 1; chapter <= Consts.ChapterCount; chapter++)
        {
            var expected = new List<BossSkillKind>();
            foreach (BossSkillConfig row in table.All)
            {
                BossSkillKind kind = Enum.Parse<BossSkillKind>(row.Skill, ignoreCase: true);
                int assignedChapter = row.ExclusiveChapter > 0 ? row.ExclusiveChapter : row.UnlockChapter;
                bool belongsToRotation = kind != BossSkillKind.Enrage && assignedChapter == chapter;
                Assert(BossSkillCatalog.IsUnlocked(kind, chapter) == (belongsToRotation || kind == BossSkillKind.Enrage),
                    $"第{chapter}章 {kind} 的可用状态与表内归属一致（所属章={assignedChapter}）");
                if (!belongsToRotation)
                {
                    continue;
                }

                expected.Add(kind);
                // 用基础数值和规则公式算期望。系数为零或触及冷却下限时，合法的相等也应通过。
                int chapterOffset = chapter - 1;
                float baseCooldown = row.Cooldown * (1f - chapterOffset * Balance.BossCooldownPerChapter);
                float expectedPower = row.Power * (1f + chapterOffset * Balance.BossPowerPerChapter);
                CheckTunedValue(chapter, kind, "冷却", Math.Max(.5f, baseCooldown), BossSkillCatalog.CooldownFor(kind, chapter, false));
                CheckTunedValue(chapter, kind, "狂暴冷却", Math.Max(.5f, baseCooldown * Balance.BossEnrageCooldownScale),
                    BossSkillCatalog.CooldownFor(kind, chapter, true));
                CheckTunedValue(chapter, kind, "伤害倍率", expectedPower, BossSkillCatalog.PowerFor(kind, chapter));
            }
            IReadOnlyList<BossSkillKind> rotation = BossSkillCatalog.RotationFor(chapter);
            Assert(expected.Count > 0 && expected.SequenceEqual(rotation),
                $"第{chapter}章主动轮转须保留导表的归属和行序（期望={string.Join(",", expected)}，实际={string.Join(",", rotation)}）");
        }
    }

    /// <summary>比较单项配置公式，并在失败时报告具体章节、技能和两个数值。</summary>
    private static void CheckTunedValue(int chapter, BossSkillKind kind, string field, float expected, float actual)
    {
        Assert(Math.Abs(expected - actual) <= .00001f, $"第{chapter}章 {kind} {field}（期望={expected:R}，实际={actual:R}）");
    }

    /// <summary>按配置的模拟秒数等待真实事件或状态。两步余量用于覆盖固定步取整。</summary>
    private static bool AdvanceUntil(BattleService battle, float seconds, Func<bool> reached)
    {
        int steps = (int)Math.Ceiling((double)seconds / Step) + 2;
        for (int i = 0; i < steps && !reached(); i++)
        {
            battle.RunRegressionEnemyAI(Step);
        }
        return reached();
    }

    /// <summary>用配置给技能完整播放留出上界。Count 表示目标数时同样容得下该招的单段播放。</summary>
    private static float CastWindow(BossSkillDef definition)
    {
        return definition.Windup + (definition.Count - 1) * definition.Interval + Balance.BossRecoverSeconds;
    }

    /// <summary>真实驱动：开战等待 → 选技能并预警 → 蓄力结束才命中 → 收招回 Idle 并记录冷却。</summary>
    private static void VerifySkillRhythm()
    {
        BattleService battle = BattleService.CreateBossRegressionFixture(1);
        Piece boss = battle.AddRegressionBoss(new BoardPos(3, 6), 2);
        battle.AddRegressionPiece(PieceKind.Shield, StarTier.One, GameSide.Player, new BoardPos(3, 5), 1000f);
        battle.RefreshRegressionGoState();
        var telegraphs = new List<BossSkillInfo>();
        var casts = new List<BossSkillInfo>();
        var skillHits = new List<BattleHitInfo>();
        object owner = new object();
        RevEvent.AddEventListener<BossSkillInfo>(Events.BossSkillTelegraph, telegraphs.Add, owner: owner);
        RevEvent.AddEventListener<BossSkillInfo>(Events.BossSkillCast, casts.Add, owner: owner);
        RevEvent.AddEventListener<BattleHitInfo>(Events.BattleHit, hit =>
        {
            if (hit.FromSkill)
            {
                skillHits.Add(hit);
            }
        }, owner: owner);
        try
        {
            BossAI ai = battle.RegressionBossAI(boss);
            float earliestOpening = Balance.BossFirstSkillSeconds;
            BossSkillKind openingSkill = BossSkillCatalog.RotationFor(1)[0];
            if (boss.HpRatio <= Balance.BossEnrageHpRatio)
            {
                // 满血即到狂暴线时，先完成独立狂暴，再按其收招后的公共间隔等待首招。
                Assert(AdvanceUntil(battle, Step, () => telegraphs.Count > 0) && telegraphs[0].Kind == BossSkillKind.Enrage,
                    "达到血线时狂暴可以先于首招");
                Assert(AdvanceUntil(battle, CastWindow(BossSkillCatalog.Get(BossSkillKind.Enrage)), () => ai.State == BossAIState.Idle),
                    "开场狂暴完成并归还状态");
                Assert(casts.Count == 1 && casts[0].Enraged && skillHits.Count == 0, "开场狂暴只提交一次状态，不造成技能伤害");
                earliestOpening = battle.BattleElapsed + Balance.BossSkillGapSeconds;
                telegraphs.Clear();
                casts.Clear();
            }
            while (battle.BattleElapsed + Step < earliestOpening)
            {
                battle.RunRegressionEnemyAI(Step);
            }
            Assert(telegraphs.Count == 0 && ai.State == BossAIState.Idle && skillHits.Count == 0, "等待首个轮转技能时没有技能伤害");
            float openingWait = Math.Max(0f, earliestOpening - battle.BattleElapsed);
            Assert(AdvanceUntil(battle, openingWait, () => telegraphs.Count > 0) && telegraphs.Count == 1,
                $"第1章首招没有在开场等待后单次预警（最早={earliestOpening:R}秒，当前={battle.BattleElapsed:R}秒，预警={telegraphs.Count}）");
            Assert(battle.BattleElapsed >= earliestOpening, $"第1章首招提前预警（最早={earliestOpening:R}秒，实际={battle.BattleElapsed:R}秒）");
            BossSkillKind kind = telegraphs[0].Kind;
            Assert(kind == openingSkill, $"第1章首招与轮转一致（期望={openingSkill}，实际={kind}）");
            Assert(ai.State == BossAI.StateOf(kind) && casts.Count == 0 && skillHits.Count == 0, "预警期间状态正确且尚未造成技能伤害");
            BossSkillDef definition = BossSkillCatalog.Get(kind);
            float castStart = battle.BattleElapsed;
            Assert(AdvanceUntil(battle, definition.Windup, () => casts.Count > 0),
                $"第1章 {kind} 蓄力超时（Windup={definition.Windup:R}秒，当前={ai.State}）");
            Assert(casts[0].Kind == kind && casts[0].Index == 0 && battle.BattleElapsed - castStart >= definition.Windup - Step * 1.01f,
                $"第1章 {kind} 第一段须在蓄力后提交（配置={definition.Windup:R}秒，实际={battle.BattleElapsed - castStart:R}秒）");
            Assert(AdvanceUntil(battle, CastWindow(definition), () => ai.State == BossAIState.Idle),
                $"第1章 {kind} 完成预警、分段和收招后回到待机（当前={ai.State}）");
            var history = ai.History;
            Assert(history.Length > 0 && history[history.Length - 1].From == BossAI.StateOf(kind) && history[history.Length - 1].To == BossAIState.Idle,
                $"第1章 {kind} 的收招记录应交接到待机");
        }
        finally
        {
            RevEvent.RemoveAllByOwner(owner);
            battle.StopEnemyAI();
        }
    }
    /// <summary>狙击锁定的是“格子”：预警期间把目标挪走，命中时不会打到它。</summary>
    private static void VerifySnipeCanBeDodged()
    {
        BattleService battle = BattleService.CreateBossRegressionFixture(BossSkillCatalog.ThemeChapter(BossSkillKind.Snipe));
        Piece boss = battle.AddRegressionBoss(new BoardPos(3, 6), 2);
        Piece target = battle.AddRegressionPiece(PieceKind.Archer, StarTier.Two, GameSide.Player, new BoardPos(0, 0), 1000f);
        battle.RefreshRegressionGoState();
        var telegraphs = new List<BossSkillInfo>();
        var hits = new List<BattleHitInfo>();
        object owner = new object();
        RevEvent.AddEventListener<BossSkillInfo>(Events.BossSkillTelegraph, telegraphs.Add, owner: owner);
        RevEvent.AddEventListener<BattleHitInfo>(Events.BattleHit, hit =>
        {
            if (hit.DamageKind == BattleDamageKind.BossSnipe)
            {
                hits.Add(hit);
            }
        }, owner: owner);
        int snipeCasts = 0;
        RevEvent.AddEventListener<BossSkillInfo>(Events.BossSkillCast, cast =>
        {
            if (cast.Kind == BossSkillKind.Snipe)
            {
                snipeCasts++;
            }
        }, owner: owner);
        try
        {
            battle.RegressionBossAI(boss);
            Assert(battle.ForceBossSkill(BossSkillKind.Snipe), "有远处目标时可以狙击");
            Assert(telegraphs.Count == 1 && telegraphs[0].A == target.Pos, "准星锁定威胁目标所在格");
            Assert(battle.Board.Move(target, new BoardPos(8, 0), respectEnemyEyes: false), "测试中玩家移开目标");
            battle.RefreshRegressionGoState();
            // 只观察狙击的命中步，避免收招后自然选到另一招，再把另一招的伤害误算成狙击无法躲避。
            Assert(AdvanceUntil(battle, BossSkillCatalog.Get(BossSkillKind.Snipe).Windup, () => snipeCasts > 0)
                && snipeCasts == 1 && hits.Count == 0 && target.Hp == target.MaxHp, "狙击实际发射，躲开准星后生命不变");
        }
        finally
        {
            RevEvent.RemoveAllByOwner(owner);
            battle.StopEnemyAI();
        }
    }
    /// <summary>弹幕不受距离限制：只放两个远角目标，验证全屏选招、每目标仅一次技能伤害和收招。</summary>
    private static void VerifyBulletRingIsGlobal()
    {
        BattleService battle = BattleService.CreateBossRegressionFixture(BossSkillCatalog.ThemeChapter(BossSkillKind.BulletRing));
        Piece boss = battle.AddRegressionBoss(new BoardPos(0, 0), 2);
        Piece first = battle.AddRegressionPiece(PieceKind.Shield, StarTier.One, GameSide.Player, new BoardPos(8, 8), 1000f);
        Piece second = battle.AddRegressionPiece(PieceKind.Shield, StarTier.One, GameSide.Player, new BoardPos(0, 8), 1000f);
        battle.RefreshRegressionGoState();
        var hits = new List<BattleHitInfo>();
        var casts = new List<BossSkillInfo>();
        object owner = new object();
        RevEvent.AddEventListener<BattleHitInfo>(Events.BattleHit, hit =>
        {
            if (hit.FromSkill)
            {
                hits.Add(hit);
            }
        }, owner: owner);
        RevEvent.AddEventListener<BossSkillInfo>(Events.BossSkillCast, casts.Add, owner: owner);
        try
        {
            BossAI ai = battle.RegressionBossAI(boss);
            Assert(battle.ForceBossSkill(BossSkillKind.BulletRing), "没有近处目标也可施放全屏弹幕");
            Assert(AdvanceUntil(battle, CastWindow(BossSkillCatalog.Get(BossSkillKind.BulletRing)), () => ai.State == BossAIState.Idle)
                && casts.Count == 1, "全屏弹幕一次命中后收招");
            Assert(hits.Count == 2, "全屏弹幕两个远处目标各结算一次，不按子弹数量重复伤害");
            Assert(hits.Exists(h => h.TargetId == first.Id) && hits.Exists(h => h.TargetId == second.Id), "两个不同远角目标都被弹幕命中");
        }
        finally
        {
            RevEvent.RemoveAllByOwner(owner);
            battle.StopEnemyAI();
        }
    }
    /// <summary>在技能所属章逐个施放通用技能，检查段数、收招和击中、瞬移、回血、召唤等业务结果。</summary>
    private static void VerifyEverySkill()
    {
        foreach (BossSkillKind kind in Enum.GetValues(typeof(BossSkillKind)))
        {
            if (kind >= BossSkillKind.StarStorm)
            {
                continue;
            } // 专属技能沿 BossSkillExpansion 和现有几何夹具验证。

            BattleService battle = BattleService.CreateBossRegressionFixture(BossSkillCatalog.ThemeChapter(kind));
            Piece boss = battle.AddRegressionBoss(new BoardPos(3, 3), 2);
            // 布置：一颗贴身、一颗在圈内、三颗远处扎堆——让每个技能都有合法目标。
            Piece near = battle.AddRegressionPiece(PieceKind.Shield, StarTier.One, GameSide.Player, new BoardPos(2, 3), 1000f);
            battle.AddRegressionPiece(PieceKind.Archer, StarTier.One, GameSide.Player, new BoardPos(6, 4), 1000f);
            battle.AddRegressionPiece(PieceKind.Archer, StarTier.Two, GameSide.Player, new BoardPos(0, 7), 1000f);
            battle.AddRegressionPiece(PieceKind.Shield, StarTier.One, GameSide.Player, new BoardPos(1, 7), 1000f);
            battle.AddRegressionPiece(PieceKind.Shield, StarTier.One, GameSide.Player, new BoardPos(1, 8), 1000f);
            battle.RefreshRegressionGoState();
            boss.TakeDamage(boss.MaxHp / 3);
            var casts = new List<BossSkillInfo>();
            object owner = new object();
            RevEvent.AddEventListener<BossSkillInfo>(Events.BossSkillCast, casts.Add, owner: owner);
            try
            {
                BossAI ai = battle.RegressionBossAI(boss);
                int enemiesBefore = battle.EnemyPieces.Count;
                int bossHpBefore = boss.Hp;
                int nearHpBefore = near.Hp;
                BoardPos posBefore = boss.Pos;
                Assert(battle.ForceBossSkill(kind), kind + " 在布置好的局面里应当可施放");
                BossSkillDef definition = BossSkillCatalog.Get(kind);
                Assert(AdvanceUntil(battle, CastWindow(definition), () => ai.State == BossAIState.Idle),
                    $"{kind} 须在配置规定的播放窗口内收招（当前={ai.State}）");
                int expected = kind == BossSkillKind.Bombard || kind == BossSkillKind.LaserSpin || kind >= BossSkillKind.MeteorShower ? definition.Count : 1;
                Assert(casts.Count == expected, kind + " 命中段数 = " + expected + "（实际 " + casts.Count + "）");
                for (int i = 0; i < casts.Count; i++)
                {
                    Assert(casts[i].Index == i && casts[i].Kind == kind, kind + " 第 " + i + " 段事件编号正确");
                }
                if (kind == BossSkillKind.Cleave && definition.Radius >= 1)
                {
                    Assert(near.Hp < nearHpBefore, "横扫预警内的贴身棋子必须承受真实伤害");
                }
                if (kind == BossSkillKind.BlinkBlast)
                {
                    Assert(boss.Pos != posBefore && battle.Board.GetPiece(boss.Pos) == boss && casts[0].A == boss.Pos && casts[0].Origin == posBefore, "瞬移后棋盘占格与事件落点一致");
                }
                if (kind == BossSkillKind.SoulDrain)
                {
                    Assert(boss.Hp > bossHpBefore, "灵魂汲取为 Boss 回血");
                }
                if (kind == BossSkillKind.Summon)
                {
                    Assert(battle.EnemyPieces.Count > enemiesBefore && battle.EnemyAICount == battle.EnemyPieces.Count, "召唤出小兵且每个小兵都有自己的状态机");
                }
                if (kind == BossSkillKind.Enrage)
                {
                    Assert(casts[0].Enraged, "狂暴命中后事件标记为狂暴");
                }
            }
            finally
            {
                RevEvent.RemoveAllByOwner(owner);
                battle.StopEnemyAI();
            }
        }
    }
    /// <summary>第一章和第四章按当前血线造局，检查能触发时恰好一次、血线不可达时保持安静。</summary>
    private static void VerifyEnrageOnce()
    {
        foreach (int chapter in new[] { 1, 4 })
        {
            BattleService battle = BattleService.CreateBossRegressionFixture(chapter);
            Piece boss = battle.AddRegressionBoss(new BoardPos(3, 6), 2);
            battle.AddRegressionPiece(PieceKind.Shield, StarTier.One, GameSide.Player, new BoardPos(0, 0), 1000f);
            battle.RefreshRegressionGoState();
            int lowHp = Math.Max(1, (int)(boss.MaxHp * Balance.BossEnrageHpRatio * .5f));
            boss.TakeDamage(boss.Hp - lowHp);
            int expected = boss.HpRatio <= Balance.BossEnrageHpRatio ? 1 : 0;
            var telegraphs = new List<BossSkillInfo>();
            object owner = new object();
            RevEvent.AddEventListener<BossSkillInfo>(Events.BossSkillTelegraph, telegraphs.Add, owner: owner);
            try
            {
                battle.RegressionBossAI(boss);
                float watchSeconds = Balance.BossFirstSkillSeconds + CastWindow(BossSkillCatalog.Get(BossSkillKind.Enrage))
                    + Balance.BossSkillGapSeconds;
                int steps = (int)Math.Ceiling((double)watchSeconds / Step) + 3;
                for (int i = 0; i < steps; i++)
                {
                    battle.RunRegressionEnemyAI(Step);
                }
                int enrages = telegraphs.FindAll(t => t.Kind == BossSkillKind.Enrage).Count;
                Assert(enrages == expected, $"第{chapter}章狂暴次数（血线={Balance.BossEnrageHpRatio:R}，期望={expected}，实际={enrages}）");
            }
            finally
            {
                RevEvent.RemoveAllByOwner(owner);
                battle.StopEnemyAI();
            }
        }
    }
    /// <summary>死亡是终态；StopEnemyAI 释放 Boss 机器；释放后不能再驱动。</summary>
    private static void VerifyLifecycle()
    {
        BattleService battle = BattleService.CreateBossRegressionFixture(3);
        Piece boss = battle.AddRegressionBoss(new BoardPos(3, 6), 2);
        battle.AddRegressionPiece(PieceKind.Shield, StarTier.One, GameSide.Player, new BoardPos(0, 0), 1000f);
        BossAI ai = battle.RegressionBossAI(boss);
        Assert(battle.EnemyAICount == 1 && battle.BossState == BossAIState.Idle, "Boss 主将使用 BossAI 而不是 EnemyAI");
        ai.Force(BossAIState.Dead, "测试死亡");
        ai.Tick(1f);
        Assert(ai.State == BossAIState.Dead, "死亡终态不会被下一次驱动复活");
        battle.StopEnemyAI();
        Assert(battle.EnemyAICount == 0 && battle.BossState == null, "回收后不再持有 Boss 状态机");
        bool rejected = false;
        try
        {
            ai.Tick(0.1f);
        }
        catch (ObjectDisposedException)
        {
            rejected = true;
        }
        Assert(rejected, "已释放的 Boss 状态机不能再驱动");
    }
    private static void Assert(bool condition, string message)
    {
        _assertions++;

        if (!condition)
        {
            throw new InvalidOperationException("Boss 回归失败：" + message);
        }
    }
}
