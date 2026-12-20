#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
// ============================================================
// EndlessService.GuardChecks.cs —— 盾战、刺客、远程出手与近战落子驻守的规则夹具。
// 只在隔离实例里建立前置条件，断言全部读真实业务结果；不碰玩家存档、不代表正常难度通关。
// ============================================================
using System;
using System.Collections.Generic;
using RevGame.Board;
using RevGame.Core;
using RevGame.Pieces;
using UnityEngine;

namespace RevGame.Endless
{
    /// <summary>本部分集中实现无尽模式服务中的守护检查相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class EndlessService
    {
        /// <summary>在独立棋局核对守护、突刺、密集连发和调阵。沿用原隔离存档，失败也恢复调用前的存档内容。</summary>
        public static object CheckGuardRules()
        {
            var passed = new List<string>();
            string previousSave = _isolatedSave;
            try
            {
                using (var s = new EndlessService())
                {
                    // 炎环棋阵：盾战在 (1,4)，以自身为中心的 3×3 防御区应为 x0~2、y3~5 共 9 格。
                    s.Begin(1, 0, 1101, true);
                    s.RefreshShieldZones();
                    Check(ZoneCells(s) == 9, "单个盾战防御区为以自身为中心的3×3共9格", passed);
                    Check(s.ShieldZone[4 * 9 + 1] && s.ShieldZone[3 * 9 + 0] && s.ShieldZone[5 * 9 + 2] && !s.ShieldZone[4 * 9 + 3], "防御区以盾战为中心（四角在区内、外一格不在）", passed);

                    // 盾击：3×3 范围（半宽 1.5 格）内的外围敌人受伤，范围外的不受伤。
                    EndlessUnit shield = UnitAt(s, 1, 4);
                    PutHorde(s, 0, 2.2f, 4.6f);
                    PutHorde(s, 1, 3.2f, 4);
                    shield.AuraAt = 0;
                    s.UpdateShieldBash(shield);
                    Check(s.Horde[0].hp < 1000 && s.Horde[1].hp == 1000, "盾战盾击打到自身3×3范围内的敌人，范围外不受伤", passed);
                    Check(shield.AuraAt > s.Run.seconds, "盾击按AuraTickSeconds间隔冷却", passed);
                    s.Horde[0] = s.Horde[1] = default(EndlessHorde);

                    // 第二个盾战 (2,5)：区为 x1~3、y4~6，与第一块重叠 2×2=4 格，并集应为 9+9-4=14。
                    s.AddPlayer(PieceKind.Shield, 2, 5, false);
                    s.RefreshShieldZones();
                    Check(ZoneCells(s) == 14, "两块防御区按并集合并（重叠不重复计）", passed);

                    // 伤害减半：水法师 (3,5) 在区内，火法师 (5,5) 在区外；同一次 40 点伤害按同一公式比较。
                    EndlessUnit inside = UnitAt(s, 3, 5), outside = UnitAt(s, 5, 5);
                    Check(inside != null && outside != null && s.InShieldZone(inside.Piece) && !s.InShieldZone(outside.Piece), "区内/区外判定正确", passed);
                    int blocks = s.BlockSerial;
                    int insideHp = inside.Piece.Hp, outsideHp = outside.Piece.Hp;
                    s.HurtPlayer(inside, 40, null);
                    s.HurtPlayer(outside, 40, null);
                    int expectedInside = Mathf.CeilToInt(40 * Mathf.Max(1 - V("DamageReductionCap"), 1 / (inside.Piece.EyeDefenseMultiplier * inside.Piece.EyeGuardDefenseMultiplier)) / (1 + V("ShieldDefenseBonus")));
                    int expectedOutside = Mathf.CeilToInt(40 * Mathf.Max(1 - V("DamageReductionCap"), 1 / (outside.Piece.EyeDefenseMultiplier * outside.Piece.EyeGuardDefenseMultiplier)));
                    Check(insideHp - inside.Piece.Hp == expectedInside && outsideHp - outside.Piece.Hp == expectedOutside, "防御区内伤害按+100%防御减半，区外不变", passed);
                    Check(s.BlockSerial == blocks + 1, "区内受击写一条格挡回执，区外不写", passed);

                    // 刺客 (4,6) 向右突刺：x=5、x=7 两只在 4 格内被贯穿，x=9.5 超出射程不受伤。
                    EndlessUnit assassin = UnitAt(s, 4, 6);
                    Check(assassin != null && assassin.Piece.Def.Kind == PieceKind.Assassin, "炎环棋阵含刺客", passed);
                    PutHorde(s, 0, 5, 6);
                    PutHorde(s, 1, 7, 6);
                    PutHorde(s, 2, 9.5f, 6);
                    int impacts = s.ImpactSerial;
                    s.AssassinThrust(assassin);
                    Check(s.Horde[0].hp < 1000 && s.Horde[1].hp < 1000 && s.Horde[2].hp == 1000, "刺客直线贯穿4格内全部敌人，射程外不受伤", passed);
                    bool thrust = false;
                    for (int serial = impacts + 1; serial <= s.ImpactSerial; serial++)
                    {
                        thrust |= s.Impacts[serial % s.Impacts.Length].route == ThrustRoute;
                    }
                    Check(thrust, "刺客出手写突刺回执", passed);
                    for (int i = 0; i < 3; i++)
                    {
                        s.Horde[i] = default(EndlessHorde);
                    }

                    // 远程攻速：开战后第一步弓箭手出手，下一次出手间隔 = 基础间隔 ÷ (眼位攻速 × (1 + 远程加成))。
                    EndlessUnit archer = UnitAt(s, 5, 3);
                    Check(archer != null && archer.Piece.Def.IsRanged, "炎环棋阵含远程弓箭手", passed);
                    s.StartWave();
                    s.Tick(.1f);
                    float expected = V("PlayerAttackSeconds") / (Mathf.Min(V("AttackSpeedCap"), archer.Piece.EyeSpeedMultiplier) * (1 + V("RangedAttackSpeedBonus")));
                    Check(Mathf.Abs(V("PlayerAttackSeconds") / s.PlayerAttackSpeed(archer) - expected) < .0001f, "远程攻击间隔乘上RangedAttackSpeedBonus", passed);
                    Check(archer.AttackAt > s.Run.seconds - .001f && archer.AttackAt <= s.Run.seconds + expected + .001f, "开战第一步按间隔出手后，下次期限落在一个间隔之内", passed);
                    Check(expected < V("SimulationStep"), "远程出手间隔短于模拟步（需要一步内连发才能兑现攻速）", passed);

                    // 连发：弓箭手身边放一只敌人，出手期限积压很久；积压只算一个 0.1 秒步长，按约 0.033 秒间隔一步内打 3~4 发，不会喷出一大串。
                    PutHorde(s, 0, 5.6f, 3);
                    archer.AttackAt = s.Run.seconds - 5;
                    int before = s.ImpactSerial;
                    s.UpdateUnits(.1f);
                    int shots = 0;
                    for (int serial = before + 1; serial <= s.ImpactSerial; serial++)
                    {
                        EndlessImpact impact = s.Impacts[serial % s.Impacts.Length];
                        shots += impact.sourceId == archer.Piece.Id && impact.combo == 0 && impact.route != ComboRoute ? 1 : 0;
                    }
                    Check(shots >= 3 && shots <= MaxAttacksPerStep, "攻速高于模拟步时一步内连发且不超过每步上限（本次 " + shots + " 发）", passed);
                    Check(archer.AttackAt > s.Run.seconds - .001f && archer.AttackAt <= s.Run.seconds + expected + .001f, "连发后下次期限落在一个间隔之内", passed);
                    s.Horde[0] = default(EndlessHorde);

                    // 不停顿：分钟节点与补牌都不改变战斗阶段；手牌按间隔补一张。
                    s.Run.hand.Clear();
                    s.Run.nextCardAt = 0;
                    s.Run.nextMinute = s.Run.seconds + .05f;
                    s.Tick(.1f);
                    Check(s.Run.phase == EndlessPhase.Fighting && s.Run.hand.Count == 1, "分钟节点不进整备、战斗中自动补牌", passed);
                    Check(s.SelectCard(0), "战斗中可以选手牌", passed);

                    // 交互修复：先点手牌，再点一枚不能合星的己方棋子 → 放下手牌、改为选中这枚棋子，并能显示移动范围、真正移动。
                    EndlessUnit swordman = UnitAt(s, 4, 2);
                    Check(swordman != null && swordman.Piece.Def.Kind == PieceKind.Swordman, "炎环剑士仍站在开局格", passed);
                    s.Run.hand.Clear();
                    s.Run.hand.Add((int)PieceKind.Priest);
                    Check(s.SelectCard(0), "战斗中先选中一张手牌", passed);
                    int handBefore = s.Run.hand.Count;
                    Check(s.ClickCell(swordman.Piece.Pos.X, swordman.Piece.Pos.Y), "选牌状态下点己方棋子被接受", passed);
                    Check(s.Run.selectedCard == -1 && s.Run.selectedUnit == swordman.Piece.Id && s.Run.hand.Count == handBefore, "点棋后放下手牌、选中该棋子，手牌不被消耗", passed);
                    BoardPos step = FreeNeighbour(s, swordman.Piece);
                    Check(s.CanPlaceAt(step.X, step.Y), "选中后空格显示为可移动（绿色范围）", passed);
                    Check(s.ClickCell(step.X, step.Y) && swordman.Piece.Pos.Equals(step), "选牌后改点的棋子可以正常移动", passed);
                }
                CheckMeleeDeployment(passed);
                object volley = CheckDenseVolleys(passed);
                return new Dictionary<string, object>
                {
                    ["success"] = true, ["passed"] = passed.Count, ["checks"] = passed, ["volley"] = volley,
                    ["scope"] = "独立规则夹具：防御区与格挡、盾击、刺客贯穿、远程连发、战斗补牌、主动调阵和近战落子驻守"
                };
            }
            finally
            {
                _isolatedSave = previousSave;
            }
        }

        /// <summary>隔离验证同距取舍、击杀后重选和穿透，再用两侧各三列守军对照逐发查询的目标与候选检查次数。</summary>
        private static object CheckDenseVolleys(List<string> passed)
        {
            using var s = new EndlessService();
            s.Begin(0, 0, 1101, true);
            s.Units.Clear();
            s.Board.Reset();
            EndlessUnit archer = s.AddPlayer(PieceKind.Archer, 0, 0, false);
            // 两个槽重叠。第一发击杀低槽并穿透次槽，第二发应打次槽并跳过待回收的低槽。
            PutHorde(s, 0, -.25f, 0);
            PutHorde(s, 1, -.25f, 0);
            PutHorde(s, 2, -.75f, 0);
            EndlessHorde weak = s.Horde[0];
            weak.hp = 1;
            s.Horde[0] = weak;
            OuterVolley shots = default;
            s.PlayerAttack(archer, ref shots);
            s.PlayerAttack(archer, ref shots);
            Check(s.DamageSerial == 4 && s.DamageReceipts[1].target == weak.id &&
                s.DamageReceipts[2].target == s.Horde[1].id && s.DamageReceipts[3].target == s.Horde[1].id &&
                s.DamageReceipts[4].target == s.Horde[2].id, "同距先打低槽，下一发换目标且死槽不消耗穿透名额", passed);

            // 斜向等距时优先水平。左侧有炮架，右侧没有，不能在两个方向之间借用判断。
            EndlessUnit mage = s.AddPlayer(PieceKind.MageFire, 1, 0, false);
            OuterVolley magic = new OuterVolley { Range = 2 };
            Check(s.OuterInRange(mage.Piece, new Vector2(-1, 1), ref magic) &&
                !s.OuterInRange(mage.Piece, Vector2.right, ref magic) &&
                s.OuterInRange(mage.Piece, Vector2.left, ref magic) &&
                !s.OuterInRange(mage.Piece, Vector2.zero, ref magic), "法师按主方向独立检查炮架，重合时不借自身", passed);
            Check(s.HasPlayerKind(PieceKind.MageFire, archer) && !s.HasPlayerKind(PieceKind.Archer, archer), "搭档排除出手者本人", passed);
            mage.Piece.TakeDamage(mage.Piece.Hp);
            Check(!s.HasPlayerKind(PieceKind.MageFire, archer), "阵亡棋尚未移出名单时已经失去搭档资格", passed);

            // 两只活敌各吃一支致死箭。无目标的第三支不再消耗随机数，不能从压缩后的尾部抽出旧槽。
            uint seed = s.Run.random;
            s.Next(2);
            s.Next(1);
            uint expectedRandom = s.Run.random;
            s.Run.random = seed;
            s.ComboRain(Vector2.zero, 2000, 0, 3, 0, archer.Piece);
            Check(!s.Horde.IsAlive(1) && !s.Horde.IsAlive(2) && s.Run.random == expectedRandom,
                "箭雨逐发排除阵亡者，目标用尽后停止推进随机数", passed);

            // 重开局清掉前面的候选。两组仅切换同一枚棋是否每发重新建表，不改变敌人的位置或生命。
            s.Begin(0, 0, 1101, true);
            s.Units.Clear();
            s.Board.Reset();
            for (int y = 0; y < 9; y++)
            {
                PutHorde(s, y * 2, -.5f, y);
                PutHorde(s, y * 2 + 1, 8.5f, y);
                for (int x = 0; x < 3; x++)
                {
                    s.AddPlayer(PieceKind.Archer, x, y, false);
                    s.AddPlayer(PieceKind.Archer, 8 - x, y, false);
                }
            }
            long freshChecks = 0, sharedChecks = 0;
            bool same = true;
            foreach (EndlessUnit unit in s.Units)
            {
                // 两组分开连续执行，确保中间没有别的查询覆盖这枚棋的普攻缓冲。
                Vector2 from = Position(unit.Piece);
                long before = s.World.CandidateChecks;
                OuterVolley fresh = default;
                for (int shot = 0; shot < MaxAttacksPerStep; shot++)
                {
                    fresh = default;
                    s.SelectOuterTarget(unit.Piece, from, false, ref fresh);
                }
                freshChecks += s.World.CandidateChecks - before;
                before = s.World.CandidateChecks;
                OuterVolley shared = default;
                for (int shot = 0; shot < MaxAttacksPerStep; shot++)
                {
                    s.SelectOuterTarget(unit.Piece, from, false, ref shared);
                    same &= fresh.Best == shared.Best;
                }
                sharedChecks += s.World.CandidateChecks - before;
                // 穿透模式保留槽序；只选主目标时需与它逐棋一致，额外对照不计入上面的访问量。
                OuterVolley ordered = default;
                s.SelectOuterTarget(unit.Piece, from, true, ref ordered);
                same &= ordered.Best == shared.Best;
            }
            Check(s.PlayerCount() == 54 && same && sharedChecks > 0 && freshChecks == MaxAttacksPerStep * sharedChecks,
                "54 枚守军各查四发，目标一致，外围候选检查次数为逐发重查的四分之一", passed);
            Check(s.DebugSpawnBoss(6) && s.Units.EnemyCount == 1 && s.BossUnit() == s.Units.EnemyAt(0),
                "密集友军中只登记一位盘外领主到敌方名单", passed);
            s.Units.RemoveAt(s.Units.Count - 1);
            Check(s.Units.EnemyCount == 0 && s.BossUnit() == null, "领主退场后敌方名单不保留旧引用", passed);
            return new Dictionary<string, object>
            {
                ["players"] = s.PlayerCount(), ["shots"] = MaxAttacksPerStep,
                ["freshChecks"] = freshChecks, ["sharedChecks"] = sharedChecks, ["sameTargets"] = same
            };
        }
        /// <summary>用固定种子复跑守眼阵的盾战落子。在敌潮实际到场后逐步核对同一枚棋的生命、模型位置和占格。</summary>
        private static void CheckMeleeDeployment(List<string> passed)
        {
            using (var s = new EndlessService())
            {
                s.Begin(2, 0, 1101, true);
                var drop = new BoardPos(4, 8);
                // 守眼阵开局只有石子盾战，这张手牌会经玩家拖放共用入口新部署一枚主力。
                Check(s.PlayCardAt(1, drop.X, drop.Y) && s.LastCardAction == "Deploy", "从守眼整备手牌部署盾战", passed);
                EndlessUnit shield = s.Find(s.LastCardTarget);
                Check(shield != null && shield.Piece.Def.Kind == PieceKind.Shield && s.Board.GetPiece(drop) == shield.Piece,
                    "新盾战占用实际落点", passed);
                Check(s.StartWave(), "部署后开始迎战", passed);

                // 推进九秒，覆盖曾经在第六秒解除保持后被敌潮拉走的回归。
                float step = V("SimulationStep");
                int steps = Mathf.CeilToInt(9f / step);
                bool stayed = true;
                for (int i = 0; i < steps; i++)
                {
                    s.Tick(step);
                    stayed &= shield.Piece.IsAlive && shield.Piece.Pos.Equals(drop) && s.Board.GetPiece(drop) == shield.Piece;
                }
                Check(s.Run.phase == EndlessPhase.Fighting && s.Run.seconds > 8.5f && s.HordeCount() > 0,
                    "固定步已越过旧保持期限且敌潮在场", passed);
                Check(stayed, "玩家部署的盾战在每个战斗固定步都留在落点", passed);
            }
        }

        /// <summary>返回无尽对局的区域格子结果。</summary>
        private static int ZoneCells(EndlessService s)
        {
            int count = 0;
            for (int i = 0; i < 81; i++)
            {
                count += s.ShieldZone[i] ? 1 : 0;
            }
            return count;
        }
        /// <summary>返回无尽对局的单位时刻结果。</summary>
        private static EndlessUnit UnitAt(EndlessService s, int x, int y)
        {
            Piece p = s.Board.GetPiece(new BoardPos(x, y));
            return p == null ? null : s.Find(p.Id);
        }
        /// <summary>在指定槽位放一只高血量外围敌人（夹具用，确保一击不死，好比较是否受伤）。</summary>
        private static void PutHorde(EndlessService s, int slot, float x, float y)
        {
            s.Horde[slot] = new EndlessHorde
            {
                active = true, id = s.Run.nextId++, gate = x < 4 ? 0 : 1, hp = 1000, maxHp = 1000, x = x, y = y, speed = 0
            };
        }
        /// <summary>返回无尽对局的空闲邻格结果。</summary>
        private static BoardPos FreeNeighbour(EndlessService s, Piece p)
        {
            int[] dx = { 1, -1, 0, 0 };
            int[] dy = { 0, 0, 1, -1 };
            for (int i = 0; i < 4; i++)
            {
                var pos = new BoardPos(p.Pos.X + dx[i], p.Pos.Y + dy[i]);
                if (pos.IsInside(9) && s.Fits(pos, p.Size, GameSide.Player, p))
                {
                    return pos;
                }
            }
            throw new InvalidOperationException("夹具找不到可移动的空格");
        }
    }
}
#endif
